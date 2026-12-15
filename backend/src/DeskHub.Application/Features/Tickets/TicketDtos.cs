using DeskHub.Application.Abstractions;
using DeskHub.Application.Common;
using DeskHub.Domain.Sla;
using DeskHub.Domain.Tickets;
using Microsoft.EntityFrameworkCore;

namespace DeskHub.Application.Features.Tickets;

public sealed record UserRefDto(Guid Id, string FullName);

public sealed record TeamRefDto(Guid Id, string Name);

public sealed record SlaDto(
    SlaStatus Status,
    DateTimeOffset? FirstResponseDueAt,
    DateTimeOffset? ResolutionDueAt,
    DateTimeOffset? FirstResponseBreachedAt,
    DateTimeOffset? ResolutionBreachedAt,
    bool IsPaused);

/// <summary>Fila de la bandeja. Para clientes, <c>Team</c>, <c>Tags</c> y <c>Sla</c> vienen en null.</summary>
public sealed record TicketListItemDto(
    Guid Id,
    long Number,
    string Subject,
    TicketStatus Status,
    TicketPriority Priority,
    UserRefDto Requester,
    UserRefDto? Assignee,
    TeamRefDto? Team,
    IReadOnlyList<string>? Tags,
    SlaDto? Sla,
    DateTimeOffset CreatedAt,
    DateTimeOffset UpdatedAt);

public sealed record AttachmentDto(Guid Id, Guid? CommentId, string FileName, string ContentType, long SizeBytes, UserRefDto UploadedBy, DateTimeOffset UploadedAt);

public sealed record CommentDto(Guid Id, UserRefDto Author, string Body, bool IsInternal, DateTimeOffset CreatedAt);

/// <summary>Detalle del ticket. Sin <c>comments.internal</c> no incluye notas ni adjuntos internos.</summary>
public sealed record TicketDetailDto(
    Guid Id,
    long Number,
    string Subject,
    string Description,
    TicketStatus Status,
    TicketPriority Priority,
    UserRefDto Requester,
    UserRefDto? Assignee,
    TeamRefDto? Team,
    IReadOnlyList<string>? Tags,
    SlaDto? Sla,
    DateTimeOffset CreatedAt,
    DateTimeOffset UpdatedAt,
    DateTimeOffset? FirstRespondedAt,
    DateTimeOffset? ResolvedAt,
    DateTimeOffset? ClosedAt,
    IReadOnlyList<CommentDto> Comments,
    IReadOnlyList<AttachmentDto> Attachments);

/// <summary>Arma los DTOs a partir de entidades ya cargadas, resolviendo nombres en una sola consulta.</summary>
public sealed class TicketMapper(ITenantDbContext db, TicketAccess access, TimeProvider clock)
{
    private const string UnknownUser = "(usuario eliminado)";

    public async Task<List<TicketListItemDto>> ToListItemsAsync(IReadOnlyList<Ticket> tickets, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(tickets);
        var now = clock.GetUtcNow();
        var names = await UserNamesAsync(tickets.SelectMany(t => new[] { t.RequesterId, t.AssigneeId ?? Guid.Empty }), cancellationToken);
        var teams = access.IsAgent ? await TeamNamesAsync(tickets.Select(t => t.TeamId), cancellationToken) : [];

        return [.. tickets.Select(t => new TicketListItemDto(
            t.Id,
            t.Number,
            t.Subject,
            t.Status,
            t.Priority,
            Ref(names, t.RequesterId),
            t.AssigneeId is { } assignee ? Ref(names, assignee) : null,
            access.IsAgent ? TeamRef(teams, t.TeamId) : null,
            access.IsAgent ? t.Tags : null,
            access.IsAgent ? Sla(t, now) : null,
            t.CreatedAt,
            t.UpdatedAt))];
    }

    /// <summary>Detalle de un ticket visible; 404 si no existe o no se ve.</summary>
    public async Task<TicketDetailDto> LoadDetailAsync(Guid ticketId, CancellationToken cancellationToken)
    {
        var ticket = await access.Visible(db.Tickets.AsNoTracking())
            .Include(t => t.Comments)
            .Include(t => t.Attachments)
            .FirstOrDefaultAsync(t => t.Id == ticketId, cancellationToken)
            ?? throw new NotFoundException(TicketAccess.NotFoundMessage);

        var internalComments = ticket.Comments.Where(c => c.IsInternal).Select(c => c.Id).ToHashSet();
        var comments = ticket.Comments
            .Where(c => access.SeesInternal || !c.IsInternal)
            .OrderBy(c => c.CreatedAt).ThenBy(c => c.Id)
            .ToList();
        var attachments = ticket.Attachments
            .Where(a => access.SeesInternal || a.CommentId is not { } commentId || !internalComments.Contains(commentId))
            .OrderBy(a => a.UploadedAt).ThenBy(a => a.Id)
            .ToList();

        var names = await UserNamesAsync(
            [ticket.RequesterId, ticket.AssigneeId ?? Guid.Empty, .. comments.Select(c => c.AuthorId), .. attachments.Select(a => a.UploadedById)],
            cancellationToken);
        var teams = access.IsAgent ? await TeamNamesAsync([ticket.TeamId], cancellationToken) : [];

        return new TicketDetailDto(
            ticket.Id,
            ticket.Number,
            ticket.Subject,
            ticket.Description,
            ticket.Status,
            ticket.Priority,
            Ref(names, ticket.RequesterId),
            ticket.AssigneeId is { } assignee ? Ref(names, assignee) : null,
            access.IsAgent ? TeamRef(teams, ticket.TeamId) : null,
            access.IsAgent ? ticket.Tags : null,
            access.IsAgent ? Sla(ticket, clock.GetUtcNow()) : null,
            ticket.CreatedAt,
            ticket.UpdatedAt,
            ticket.FirstRespondedAt,
            ticket.ResolvedAt,
            ticket.ClosedAt,
            [.. comments.Select(c => new CommentDto(c.Id, Ref(names, c.AuthorId), c.Body, c.IsInternal, c.CreatedAt))],
            [.. attachments.Select(a => new AttachmentDto(a.Id, a.CommentId, a.FileName, a.ContentType, a.SizeBytes, Ref(names, a.UploadedById), a.UploadedAt))]);
    }

    private static SlaDto Sla(Ticket ticket, DateTimeOffset now) => new(
        ticket.SlaStatusAt(now),
        ticket.Sla.FirstResponseDueAt,
        ticket.Sla.ResolutionDueAt,
        ticket.Sla.FirstResponseBreachedAt,
        ticket.Sla.ResolutionBreachedAt,
        ticket.Sla.IsPaused);

    private static UserRefDto Ref(Dictionary<Guid, string> names, Guid id) => new(id, names.GetValueOrDefault(id, UnknownUser));

    private static TeamRefDto? TeamRef(Dictionary<Guid, string> teams, Guid? id) =>
        id is { } teamId && teams.TryGetValue(teamId, out var name) ? new TeamRefDto(teamId, name) : null;

    private async Task<Dictionary<Guid, string>> UserNamesAsync(IEnumerable<Guid> ids, CancellationToken cancellationToken)
    {
        var distinct = ids.Where(id => id != Guid.Empty).Distinct().ToList();
        return await db.Users.AsNoTracking().Where(u => distinct.Contains(u.Id)).ToDictionaryAsync(u => u.Id, u => u.FullName, cancellationToken);
    }

    private async Task<Dictionary<Guid, string>> TeamNamesAsync(IEnumerable<Guid?> ids, CancellationToken cancellationToken)
    {
        var distinct = ids.OfType<Guid>().Distinct().ToList();
        return await db.Teams.AsNoTracking().Where(t => distinct.Contains(t.Id)).ToDictionaryAsync(t => t.Id, t => t.Name, cancellationToken);
    }
}
