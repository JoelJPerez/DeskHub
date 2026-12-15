using System.Text.Json;
using DeskHub.Application.Abstractions;
using DeskHub.Application.Common;
using DeskHub.Domain.Tickets;
using DeskHub.Domain.Users;
using FluentValidation;
using Mediator;
using Microsoft.EntityFrameworkCore;

namespace DeskHub.Application.Features.Tickets;

// ---------- Comentarios ----------

/// <summary>
/// Respuesta pública o nota interna. La primera respuesta pública de un agente abre el ticket y cuenta
/// para el SLA; la respuesta del solicitante en "En espera" o "Resuelto" lo reabre.
/// </summary>
public sealed record AddCommentCommand(Guid TicketId, string Body, bool IsInternal) : ICommand<CommentDto>;

public sealed class AddCommentValidator : AbstractValidator<AddCommentCommand>
{
    public AddCommentValidator() =>
        RuleFor(x => x.Body)
            .NotEmpty().WithMessage("El comentario no puede estar vacío.")
            .MaximumLength(TicketComment.BodyMaxLength).WithMessage($"El comentario no puede superar {TicketComment.BodyMaxLength} caracteres.");
}

public sealed class AddCommentHandler(ITenantDbContext db, TicketAccess access, ICurrentUser currentUser, TimeProvider clock)
    : ICommandHandler<AddCommentCommand, CommentDto>
{
    public async ValueTask<CommentDto> Handle(AddCommentCommand command, CancellationToken cancellationToken)
    {
        if (command.IsInternal && !currentUser.HasPermission(Permissions.Comments.Internal))
        {
            throw new ForbiddenException("Solo los agentes pueden escribir notas internas.");
        }

        var ticket = await access.FindAsync(command.TicketId, cancellationToken);
        var comment = ticket.AddComment(currentUser.UserId, authorIsAgent: access.IsAgent, command.Body, command.IsInternal, clock.GetUtcNow());
        await db.SaveChangesAsync(cancellationToken);

        var author = await db.Users.AsNoTracking().Where(u => u.Id == comment.AuthorId).Select(u => u.FullName).SingleAsync(cancellationToken);
        return new CommentDto(comment.Id, new UserRefDto(comment.AuthorId, author), comment.Body, comment.IsInternal, comment.CreatedAt);
    }
}

// ---------- Timeline ----------

/// <summary>Entrada del timeline. <c>Data</c> trae los detalles del cambio (estado de/a, asignado, tags...).</summary>
public sealed record ActivityDto(Guid Id, TicketActivityType Type, UserRefDto? Actor, JsonElement? Data, DateTimeOffset OccurredAt);

/// <summary>Timeline completo del ticket (solo agentes: incluye las notas internas).</summary>
public sealed record GetTicketActivityQuery(Guid TicketId) : IQuery<IReadOnlyList<ActivityDto>>;

public sealed class GetTicketActivityHandler(ITenantDbContext db, TicketAccess access) : IQueryHandler<GetTicketActivityQuery, IReadOnlyList<ActivityDto>>
{
    public async ValueTask<IReadOnlyList<ActivityDto>> Handle(GetTicketActivityQuery query, CancellationToken cancellationToken)
    {
        if (!await access.Visible(db.Tickets).AnyAsync(t => t.Id == query.TicketId, cancellationToken))
        {
            throw new NotFoundException(TicketAccess.NotFoundMessage);
        }

        // Los Id son GUID secuenciales: dentro del mismo instante conservan el orden en que se registraron.
        var activities = await db.TicketActivities.AsNoTracking()
            .Where(a => a.TicketId == query.TicketId)
            .OrderBy(a => a.OccurredAt).ThenBy(a => a.Id)
            .ToListAsync(cancellationToken);

        var actorIds = activities.Select(a => a.ActorId).OfType<Guid>().Distinct().ToList();
        var names = await db.Users.AsNoTracking().Where(u => actorIds.Contains(u.Id)).ToDictionaryAsync(u => u.Id, u => u.FullName, cancellationToken);

        return [.. activities.Select(a => new ActivityDto(
            a.Id,
            a.Type,
            a.ActorId is { } actor ? new UserRefDto(actor, names.GetValueOrDefault(actor, "(usuario eliminado)")) : null,
            a.Data is null ? null : JsonElement.Parse(a.Data),
            a.OccurredAt))];
    }
}
