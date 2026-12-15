using System.Collections.Concurrent;
using System.Security.Claims;
using DeskHub.Domain.Users;
using DeskHub.Infrastructure.Identity;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Authorization;
using Microsoft.Extensions.Options;

namespace DeskHub.Api.Authorization;

/// <summary>El rol del token debe tener el permiso (matriz <see cref="RolePermissions"/>).</summary>
public sealed class PermissionRequirement(string permission) : IAuthorizationRequirement
{
    public string Permission { get; } = permission;
}

public sealed class PermissionAuthorizationHandler : AuthorizationHandler<PermissionRequirement>
{
    public const string FailureMessage = "No tiene permiso para realizar esta acción.";

    protected override Task HandleRequirementAsync(AuthorizationHandlerContext context, PermissionRequirement requirement)
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(requirement);

        if (Enum.TryParse<Role>(context.User.FindFirstValue(DeskHubClaims.Role), out var role)
            && RolePermissions.Has(role, requirement.Permission))
        {
            context.Succeed(requirement);
        }
        else
        {
            context.Fail(new AuthorizationFailureReason(this, FailureMessage));
        }

        return Task.CompletedTask;
    }
}

/// <summary>
/// Construye bajo demanda las policies <c>perm:{permiso}</c>: usuario autenticado, token del tenant
/// resuelto (TenantMatch) y el permiso. Los demás nombres los resuelve el proveedor por defecto.
/// </summary>
public sealed class PermissionPolicyProvider(IOptions<AuthorizationOptions> options) : DefaultAuthorizationPolicyProvider(options)
{
    public const string Prefix = "perm:";

    private readonly ConcurrentDictionary<string, AuthorizationPolicy> _policies = new(StringComparer.Ordinal);

    public override Task<AuthorizationPolicy?> GetPolicyAsync(string policyName)
    {
        ArgumentNullException.ThrowIfNull(policyName);

        if (!policyName.StartsWith(Prefix, StringComparison.Ordinal))
        {
            return base.GetPolicyAsync(policyName);
        }

        var permission = policyName[Prefix.Length..];
        if (!Permissions.All.Contains(permission))
        {
            throw new InvalidOperationException($"El permiso '{permission}' no existe.");
        }

        return Task.FromResult<AuthorizationPolicy?>(_policies.GetOrAdd(permission, static p =>
            new AuthorizationPolicyBuilder(JwtBearerDefaults.AuthenticationScheme)
                .RequireAuthenticatedUser()
                .AddRequirements(new TenantMatchRequirement(), new PermissionRequirement(p))
                .Build()));
    }
}

public static class PermissionEndpointExtensions
{
    /// <summary>Exige todos los permisos indicados (además del usuario autenticado y el tenant del token).</summary>
    public static TBuilder RequirePermission<TBuilder>(this TBuilder builder, params string[] permissions)
        where TBuilder : IEndpointConventionBuilder =>
        builder.RequireAuthorization([.. permissions.Select(p => PermissionPolicyProvider.Prefix + p)]);
}
