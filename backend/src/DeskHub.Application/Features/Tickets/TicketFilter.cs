using System.Linq.Expressions;
using System.Text.RegularExpressions;
using DeskHub.Application.Common;
using DeskHub.Domain.Sla;
using DeskHub.Domain.Tickets;
using FluentValidation;
using Microsoft.EntityFrameworkCore;

namespace DeskHub.Application.Features.Tickets;

public enum AssigneeFilter
{
    Any,
    Me,
    None,
}

/// <summary>
/// Filtros de la bandeja. Las vistas guardadas los persisten tal cual en JSON. Para clientes solo aplican
/// estado, prioridad y texto: equipo, tags, asignado y SLA son filtros de agente y se ignoran.
/// </summary>
public sealed record TicketFilter(
    IReadOnlyList<TicketStatus>? Status = null,
    IReadOnlyList<TicketPriority>? Priority = null,
    AssigneeFilter Assignee = AssigneeFilter.Any,
    Guid? TeamId = null,
    IReadOnlyList<string>? Tags = null,
    string? Q = null,
    SlaStatus? Sla = null)
{
    public const int QMaxLength = 200;

    public static TicketFilter Empty { get; } = new();
}

public sealed class TicketFilterValidator : AbstractValidator<TicketFilter>
{
    public TicketFilterValidator()
    {
        RuleForEach(x => x.Status).IsInEnum().WithMessage("El estado no es válido.");
        RuleForEach(x => x.Priority).IsInEnum().WithMessage("La prioridad no es válida.");
        RuleFor(x => x.Assignee).IsInEnum().WithMessage("El filtro de asignado debe ser 'any', 'me' o 'none'.");
        RuleFor(x => x.Sla).IsInEnum().WithMessage("El estado de SLA no es válido.");
        RuleFor(x => x.Q).MaximumLength(TicketFilter.QMaxLength).WithMessage($"La búsqueda no puede superar {TicketFilter.QMaxLength} caracteres.");
        RuleFor(x => x.Tags).Must(t => t is null || t.Count <= Ticket.MaxTags)
            .WithMessage($"Puede filtrar por como máximo {Ticket.MaxTags} tags.");
        RuleForEach(x => x.Tags).NotEmpty().WithMessage("Los tags no pueden estar vacíos.")
            .MaximumLength(Ticket.TagMaxLength).WithMessage($"Cada tag puede tener como máximo {Ticket.TagMaxLength} caracteres.");
    }
}

/// <summary>Orden de la bandeja: lista blanca de campos, con <c>-</c> para descendente.</summary>
public static partial class TicketSort
{
    public const string Default = "-updatedAt";

    public static readonly IReadOnlyList<string> Fields = ["number", "createdAt", "updatedAt", "priority", "status"];

    public static bool IsValid(string? sort) =>
        sort is null || Fields.Contains(sort.TrimStart('-'), StringComparer.Ordinal) && sort.LastIndexOf('-') <= 0;

    public static string Describe() => $"El orden debe ser uno de: {string.Join(", ", Fields)} (con '-' delante para descendente).";

    public static IOrderedQueryable<Ticket> Apply(IQueryable<Ticket> tickets, string? sort)
    {
        ArgumentNullException.ThrowIfNull(tickets);
        sort ??= Default;
        var descending = sort.StartsWith('-');
        var ordered = sort.TrimStart('-') switch
        {
            "number" => By(tickets, t => t.Number, descending),
            "createdAt" => By(tickets, t => t.CreatedAt, descending),
            "priority" => By(tickets, PriorityRank, descending),
            "status" => By(tickets, StatusRank, descending),
            _ => By(tickets, t => t.UpdatedAt, descending),
        };

        return ordered.ThenByDescending(t => t.Number);
    }

    // Los enums se guardan como texto: ordenar por la columna daría orden alfabético, no de negocio.
    private static readonly Expression<Func<Ticket, int>> PriorityRank = t =>
        t.Priority == TicketPriority.Low ? 0 : t.Priority == TicketPriority.Normal ? 1 : t.Priority == TicketPriority.High ? 2 : 3;

    private static readonly Expression<Func<Ticket, int>> StatusRank = t =>
        t.Status == TicketStatus.New ? 0 : t.Status == TicketStatus.Open ? 1 : t.Status == TicketStatus.Pending ? 2 : t.Status == TicketStatus.Resolved ? 3 : 4;

    private static IOrderedQueryable<Ticket> By<TKey>(IQueryable<Ticket> tickets, Expression<Func<Ticket, TKey>> key, bool descending) =>
        descending ? tickets.OrderByDescending(key) : tickets.OrderBy(key);
}

public static partial class TicketFilters
{
    /// <summary>Aplica el filtro. <paramref name="agentFilters"/> es false para clientes.</summary>
    public static IQueryable<Ticket> Apply(IQueryable<Ticket> tickets, TicketFilter filter, bool agentFilters, Guid currentUserId, DateTimeOffset now)
    {
        ArgumentNullException.ThrowIfNull(tickets);
        ArgumentNullException.ThrowIfNull(filter);

        if (filter.Status is { Count: > 0 } statuses)
        {
            tickets = tickets.Where(t => statuses.Contains(t.Status));
        }

        if (filter.Priority is { Count: > 0 } priorities)
        {
            tickets = tickets.Where(t => priorities.Contains(t.Priority));
        }

        if (!string.IsNullOrWhiteSpace(filter.Q))
        {
            var text = filter.Q.Trim();
            var pattern = Paging.LikeContains(text);
            var number = NumberPattern().Match(text);
            if (number.Success && long.TryParse(number.Groups[1].Value, out var ticketNumber))
            {
                tickets = tickets.Where(t => t.Number == ticketNumber
                    || EF.Functions.Like(t.Subject, pattern));
            }
            else
            {
                tickets = tickets.Where(t => EF.Functions.Like(t.Subject, pattern)
                    || EF.Functions.Like(t.Description, pattern));
            }
        }

        if (!agentFilters)
        {
            return tickets;
        }

        tickets = filter.Assignee switch
        {
            AssigneeFilter.Me => tickets.Where(t => t.AssigneeId == currentUserId),
            AssigneeFilter.None => tickets.Where(t => t.AssigneeId == null),
            _ => tickets,
        };

        if (filter.TeamId is { } teamId)
        {
            tickets = tickets.Where(t => t.TeamId == teamId);
        }

        // Todos los tags indicados deben estar en el ticket.
        foreach (var tag in Ticket.NormalizeTags(filter.Tags ?? []))
        {
            tickets = tickets.Where(t => t.Tags.Contains(tag));
        }

        if (filter.Sla is { } sla)
        {
            tickets = tickets.Where(SlaStatusFilter.For(sla, now));
        }

        return tickets;
    }

    [GeneratedRegex(@"^#?(\d{1,18})$", RegexOptions.CultureInvariant)]
    private static partial Regex NumberPattern();
}
