using DeskHub.Application.Abstractions;
using DeskHub.Application.Common;
using DeskHub.Domain.Catalog;
using DeskHub.Domain.Common;
using DeskHub.Domain.Sla;
using DeskHub.Domain.Teams;
using DeskHub.Domain.Tickets;
using DeskHub.Domain.Users;
using Microsoft.EntityFrameworkCore;

namespace DeskHub.Application.Features.Tickets;

/// <summary>La política SLA de un equipo o, si no tiene, la del tenant.</summary>
public static class SlaPolicyResolver
{
    public static async Task<SlaPolicy> ResolveAsync(ITenantDbContext db, Guid? teamId, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(db);
        if (teamId is { } id)
        {
            var policyId = await db.Teams.Where(t => t.Id == id).Select(t => t.SlaPolicyId).FirstOrDefaultAsync(cancellationToken);
            if (policyId is { } pid)
            {
                return await db.SlaPolicies.AsNoTracking().FirstAsync(p => p.Id == pid, cancellationToken);
            }
        }

        return await db.SlaPolicies.AsNoTracking().FirstAsync(p => p.IsDefault, cancellationToken);
    }
}

/// <summary>
/// Referencias del cuerpo de la solicitud. Una que no existe y una de otro tenant dan el mismo 422:
/// cada tenant tiene su propio schema, así que para la consulta las dos son simplemente "no existe".
/// </summary>
public static class TicketReferences
{
    public const string TeamNotFound = "El equipo indicado no existe.";
    public const string RequesterInvalid = "El solicitante indicado no existe o no es un cliente activo.";
    public const string AssigneeInvalid = "El usuario indicado no existe o no es un agente activo.";

    public static async Task<Team> TeamAsync(ITenantDbContext db, Guid teamId, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(db);
        return await db.Teams.AsNoTracking().FirstOrDefaultAsync(t => t.Id == teamId, cancellationToken)
            ?? throw new DomainException(TeamNotFound);
    }

    public static async Task EnsureCustomerAsync(ITenantDbContext db, Guid userId, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(db);
        if (!await db.Users.AnyAsync(u => u.Id == userId && u.IsActive && u.Role == Role.Customer, cancellationToken))
        {
            throw new DomainException(RequesterInvalid);
        }
    }

    public static async Task EnsureAgentAsync(ITenantDbContext db, Guid userId, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(db);
        if (!await db.Users.AnyAsync(u => u.Id == userId && u.IsActive && u.Role != Role.Customer, cancellationToken))
        {
            throw new DomainException(AssigneeInvalid);
        }
    }
}

/// <summary>
/// Round-robin con concurrencia optimista sobre <see cref="TeamMember"/>. El reclamo se guarda en su propio
/// SaveChanges, <b>antes</b> de tocar el ticket: así un reintento solo recarga miembros y nunca deja
/// registrada una asignación que no ocurrió. Si después falla el guardado del ticket, la rotación avanza
/// un puesto sin asignar a nadie, lo que es inofensivo.
/// </summary>
public sealed class RoundRobinAssigner(ITenantDbContext db, ITenantContext tenant, TimeProvider clock)
{
    public const int MaxAttempts = 5;

    /// <summary>Si el equipo asigna solo y el plan lo incluye, reclama al siguiente agente; si no, null.</summary>
    public async Task<Guid?> TryClaimForTeamAsync(Guid? teamId, CancellationToken cancellationToken)
    {
        if (teamId is not { } id || !PlanGuard.Includes(tenant.Tenant, PlanFeatures.RoundRobinAssignment))
        {
            return null;
        }

        var autoAssign = await db.Teams.Where(t => t.Id == id).Select(t => t.AutoAssign).FirstOrDefaultAsync(cancellationToken);
        return autoAssign ? await ClaimNextAsync(id, cancellationToken) : null;
    }

    /// <summary>Reclama al siguiente agente disponible del equipo; null si no hay ninguno.</summary>
    public async Task<Guid?> ClaimNextAsync(Guid teamId, CancellationToken cancellationToken)
    {
        var members = await db.TeamMembers.Where(m => m.TeamId == teamId).ToListAsync(cancellationToken);
        var memberIds = members.Select(m => m.UserId).ToList();
        var users = await db.Users.AsNoTracking()
            .Where(u => memberIds.Contains(u.Id))
            .Select(u => new { u.Id, u.IsActive, u.Role })
            .ToDictionaryAsync(u => u.Id, cancellationToken);

        for (var attempt = 1; ; attempt++)
        {
            var next = RoundRobin.PickNext(members
                .Where(m => users.ContainsKey(m.UserId))
                .Select(m => new RoundRobinCandidate(m.UserId, m.IsAvailable, users[m.UserId].IsActive, users[m.UserId].Role, m.LastAssignedAt)));
            if (next is not { } userId)
            {
                return null;
            }

            members.Single(m => m.UserId == userId).RecordAssignment(clock.GetUtcNow());
            try
            {
                await db.SaveChangesAsync(cancellationToken);
                return userId;
            }
            catch (DbUpdateConcurrencyException ex) when (attempt < MaxAttempts)
            {
                // Otro request reclamó a la vez. Se recargan TODOS los miembros (no solo el del conflicto):
                // elegir de nuevo con los demás desactualizados llevaría a otro conflicto seguro.
                await Task.Delay(Random.Shared.Next(5, 25 * attempt), cancellationToken);
                foreach (var member in members.ToList())
                {
                    var entry = ex.Entries.FirstOrDefault(e => ReferenceEquals(e.Entity, member)) ?? db.Entry(member);
                    await entry.ReloadAsync(cancellationToken);
                    if (entry.State == EntityState.Detached)
                    {
                        members.Remove(member);
                    }
                }
            }
        }
    }
}
