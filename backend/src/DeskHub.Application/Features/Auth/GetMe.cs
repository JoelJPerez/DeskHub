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
    MeTenantDto Tenant);

/// <summary>Perfil del usuario autenticado, con sus permisos derivados del rol.</summary>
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
            new MeTenantDto(tenant.Slug, tenant.Name, tenant.PlanCode));
    }
}
