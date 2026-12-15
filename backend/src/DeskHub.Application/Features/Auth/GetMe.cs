using DeskHub.Application.Abstractions;
using DeskHub.Application.Common;
using DeskHub.Domain.Users;
using Mediator;
using Microsoft.EntityFrameworkCore;

namespace DeskHub.Application.Features.Auth;

public sealed record MeTenantDto(string Slug, string Name, string PlanCode);

public sealed record MeDto(
    Guid Id,
    string Email,
    string FullName,
    string Role,
    IReadOnlyList<string> Permissions,
    bool? IsAvailable,
    MeTenantDto Tenant);

/// <summary>
/// Perfil del usuario autenticado, con sus permisos derivados del rol. <c>IsAvailable</c> es la
/// disponibilidad para el round-robin; es null si el usuario no pertenece a ningún equipo.
/// </summary>
public sealed record GetMeQuery : IQuery<MeDto>;

public sealed class GetMeHandler(ITenantDbContext db, ITenantContext tenantContext, ICurrentUser currentUser)
    : IQueryHandler<GetMeQuery, MeDto>
{
    public async ValueTask<MeDto> Handle(GetMeQuery query, CancellationToken cancellationToken)
    {
        var user = await db.Users.AsNoTracking().FirstOrDefaultAsync(u => u.Id == currentUser.UserId, cancellationToken);
        if (user is null || !user.IsActive)
        {
            throw new UnauthorizedException("La sesión ya no es válida.");
        }

        var tenant = tenantContext.Tenant;
        return new MeDto(
            user.Id,
            user.Email,
            user.FullName,
            user.Role.ToString(),
            RolePermissions.For(user.Role),
            await AvailabilityAsync(db, user.Id, cancellationToken),
            new MeTenantDto(tenant.Slug, tenant.Name, tenant.PlanCode));
    }

    /// <summary>La disponibilidad se guarda en cada membresía y siempre se cambia en todas a la vez.</summary>
    internal static async Task<bool?> AvailabilityAsync(ITenantDbContext db, Guid userId, CancellationToken cancellationToken)
    {
        var memberships = await db.TeamMembers.AsNoTracking()
            .Where(m => m.UserId == userId)
            .Select(m => m.IsAvailable)
            .ToListAsync(cancellationToken);

        return memberships.Count == 0 ? null : memberships.TrueForAll(available => available);
    }
}

/// <summary>El agente se marca disponible o no para recibir tickets por round-robin (en todos sus equipos).</summary>
public sealed record SetMyAvailabilityCommand(bool IsAvailable) : ICommand;

public sealed class SetMyAvailabilityHandler(ITenantDbContext db, ICurrentUser currentUser) : ICommandHandler<SetMyAvailabilityCommand>
{
    public async ValueTask<Unit> Handle(SetMyAvailabilityCommand command, CancellationToken cancellationToken)
    {
        var memberships = await db.TeamMembers.Where(m => m.UserId == currentUser.UserId).ToListAsync(cancellationToken);
        if (memberships.Count == 0)
        {
            throw new DeskHub.Domain.Common.DomainException("No pertenece a ningún equipo: la disponibilidad solo aplica a la asignación automática de un equipo.");
        }

        foreach (var membership in memberships)
        {
            membership.SetAvailability(command.IsAvailable);
        }

        await db.SaveChangesAsync(cancellationToken);
        return Unit.Value;
    }
}
