using System.Linq.Expressions;
using DeskHub.Domain.Tickets;

namespace DeskHub.Domain.Sla;

/// <summary>Estado del SLA de un ticket en un instante dado.</summary>
public enum SlaStatus
{
    OnTrack,
    AtRisk,
    Breached,
    Met,
    Paused,
}

/// <summary>
/// Regla del estado del SLA escrita una sola vez como expresiones: EF las traduce a SQL para el filtro
/// de la bandeja y el dominio las compila para <see cref="Ticket.SlaStatusAt"/>, así las dos coinciden.
/// Precedencia: Incumplido > En riesgo > Pausado > En curso; un ticket resuelto o cerrado está Cumplido
/// o Incumplido. Solo el reloj de resolución se pausa.
/// </summary>
public static class SlaStatusFilter
{
    private static readonly Dictionary<SlaStatus, Expression<Func<Ticket, DateTimeOffset, bool>>> Rules = new()
    {
        // Incumplido: ya registrado, o vencido sin estar resuelto.
        [SlaStatus.Breached] = (t, now) =>
            t.Sla.FirstResponseBreachedAt != null || t.Sla.ResolutionBreachedAt != null
            || (t.Status != TicketStatus.Resolved && t.Status != TicketStatus.Closed
                && ((t.FirstRespondedAt == null && t.Sla.FirstResponseDueAt < now)
                    || (t.Sla.PausedAt == null && t.Sla.ResolutionDueAt < now)
                    || (t.Sla.PausedAt != null && t.Sla.ResolutionDueAt < t.Sla.PausedAt))),

        [SlaStatus.Met] = (t, now) =>
            (t.Status == TicketStatus.Resolved || t.Status == TicketStatus.Closed)
            && t.Sla.FirstResponseBreachedAt == null && t.Sla.ResolutionBreachedAt == null,

        [SlaStatus.AtRisk] = (t, now) =>
            t.Status != TicketStatus.Resolved && t.Status != TicketStatus.Closed
            && t.Sla.FirstResponseBreachedAt == null && t.Sla.ResolutionBreachedAt == null
            && !(t.FirstRespondedAt == null && t.Sla.FirstResponseDueAt < now)
            && !(t.Sla.PausedAt == null && t.Sla.ResolutionDueAt < now)
            && !(t.Sla.PausedAt != null && t.Sla.ResolutionDueAt < t.Sla.PausedAt)
            && ((t.FirstRespondedAt == null && t.Sla.FirstResponseAtRiskAt <= now)
                || (t.Sla.PausedAt == null && t.Sla.ResolutionAtRiskAt <= now)),

        [SlaStatus.Paused] = (t, now) =>
            t.Status != TicketStatus.Resolved && t.Status != TicketStatus.Closed
            && t.Sla.FirstResponseBreachedAt == null && t.Sla.ResolutionBreachedAt == null
            && !(t.FirstRespondedAt == null && t.Sla.FirstResponseDueAt < now)
            && !(t.Sla.PausedAt != null && t.Sla.ResolutionDueAt < t.Sla.PausedAt)
            && !(t.FirstRespondedAt == null && t.Sla.FirstResponseAtRiskAt <= now)
            && t.Sla.PausedAt != null,

        [SlaStatus.OnTrack] = (t, now) =>
            t.Status != TicketStatus.Resolved && t.Status != TicketStatus.Closed
            && t.Sla.FirstResponseBreachedAt == null && t.Sla.ResolutionBreachedAt == null
            && !(t.FirstRespondedAt == null && t.Sla.FirstResponseDueAt < now)
            && !(t.FirstRespondedAt == null && t.Sla.FirstResponseAtRiskAt <= now)
            && t.Sla.PausedAt == null
            && !(t.Sla.ResolutionDueAt < now)
            && !(t.Sla.ResolutionAtRiskAt <= now),
    };

    private static readonly SlaStatus[] Precedence = [SlaStatus.Breached, SlaStatus.Met, SlaStatus.AtRisk, SlaStatus.Paused, SlaStatus.OnTrack];

    private static readonly Lazy<Dictionary<SlaStatus, Func<Ticket, DateTimeOffset, bool>>> Compiled =
        new(() => Rules.ToDictionary(r => r.Key, r => r.Value.Compile()));

    /// <summary>Filtro traducible a SQL. <paramref name="now"/> viaja como parámetro, no como constante.</summary>
    public static Expression<Func<Ticket, bool>> For(SlaStatus status, DateTimeOffset now)
    {
        var rule = Rules[status];
        Expression<Func<DateTimeOffset>> nowAccessor = () => now;
        var body = new ParameterReplacer(rule.Parameters[1], nowAccessor.Body).Visit(rule.Body);
        return Expression.Lambda<Func<Ticket, bool>>(body, rule.Parameters[0]);
    }

    public static SlaStatus Evaluate(Ticket ticket, DateTimeOffset now)
    {
        ArgumentNullException.ThrowIfNull(ticket);
        foreach (var status in Precedence)
        {
            if (Compiled.Value[status](ticket, now))
            {
                return status;
            }
        }

        // Inalcanzable: las reglas cubren todos los casos (lo prueban los tests de equivalencia).
        return SlaStatus.OnTrack;
    }

    private sealed class ParameterReplacer(ParameterExpression parameter, Expression replacement) : ExpressionVisitor
    {
        protected override Expression VisitParameter(ParameterExpression node) =>
            node == parameter ? replacement : base.VisitParameter(node);
    }
}
