using DeskHub.Domain.Users;

namespace DeskHub.Domain.Teams;

/// <summary>Miembro de un equipo con los datos que necesita el round-robin.</summary>
public sealed record RoundRobinCandidate(Guid UserId, bool IsAvailable, bool IsActive, Role Role, DateTimeOffset? LastAssignedAt);

/// <summary>Elección del siguiente agente de un equipo.</summary>
public static class RoundRobin
{
    /// <summary>
    /// Entre los miembros disponibles, activos y con rol de agente, elige al que lleva más tiempo sin
    /// recibir un ticket (quien nunca recibió uno va primero). Un empate se resuelve por <c>UserId</c>.
    /// </summary>
    public static Guid? PickNext(IEnumerable<RoundRobinCandidate> candidates)
    {
        ArgumentNullException.ThrowIfNull(candidates);

        return candidates
            .Where(c => c.IsAvailable && c.IsActive && c.Role != Role.Customer)
            .OrderBy(c => c.LastAssignedAt.HasValue)
            .ThenBy(c => c.LastAssignedAt)
            .ThenBy(c => c.UserId)
            .Select(c => (Guid?)c.UserId)
            .FirstOrDefault();
    }
}
