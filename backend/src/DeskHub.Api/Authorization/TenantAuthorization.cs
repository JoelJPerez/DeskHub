using System.Security.Claims;
using DeskHub.Application.Abstractions;
using DeskHub.Domain.Users;
using DeskHub.Infrastructure.Identity;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Authorization.Policy;

namespace DeskHub.Api.Authorization;

/// <summary>El claim <c>tid</c> del token debe ser el tenant resuelto del request.</summary>
public sealed class TenantMatchRequirement : IAuthorizationRequirement;

public sealed class TenantMatchHandler(ITenantContext tenantContext) : AuthorizationHandler<TenantMatchRequirement>
{
    public const string FailureMessage = "El token no pertenece a este tenant.";

    protected override Task HandleRequirementAsync(AuthorizationHandlerContext context, TenantMatchRequirement requirement)
    {
        ArgumentNullException.ThrowIfNull(context);

        var claim = context.User.FindFirstValue(DeskHubClaims.TenantId);
        if (tenantContext.IsResolved && Guid.TryParse(claim, out var tenantId) && tenantId == tenantContext.Tenant.Id)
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

/// <summary>Responde 401 y 403 en formato ProblemDetails, con el motivo del rechazo cuando lo hay.</summary>
public sealed class ProblemDetailsAuthorizationResultHandler(IProblemDetailsService problems) : IAuthorizationMiddlewareResultHandler
{
    private readonly AuthorizationMiddlewareResultHandler _default = new();

    public async Task HandleAsync(RequestDelegate next, HttpContext context, AuthorizationPolicy policy, PolicyAuthorizationResult authorizeResult)
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(authorizeResult);

        if (authorizeResult.Challenged)
        {
            await context.ChallengeAsync();
            await WriteAsync(context, StatusCodes.Status401Unauthorized, "No autenticado",
                "Inicie sesión para continuar. El token no se envió, es inválido o expiró.");
            return;
        }

        if (authorizeResult.Forbidden)
        {
            var reason = authorizeResult.AuthorizationFailure?.FailureReasons.FirstOrDefault()?.Message
                ?? "No tiene permiso para realizar esta acción.";
            context.Response.StatusCode = StatusCodes.Status403Forbidden;
            await WriteAsync(context, StatusCodes.Status403Forbidden, "Acceso denegado", reason);
            return;
        }

        await _default.HandleAsync(next, context, policy, authorizeResult);
    }

    private Task WriteAsync(HttpContext context, int status, string title, string detail)
    {
        context.Response.StatusCode = status;
        return problems.WriteAsync(new ProblemDetailsContext
        {
            HttpContext = context,
            ProblemDetails = { Status = status, Title = title, Detail = detail },
        }).AsTask();
    }
}

/// <summary>Usuario autenticado a partir de los claims del JWT.</summary>
public sealed class HttpCurrentUser(IHttpContextAccessor accessor) : ICurrentUser
{
    private ClaimsPrincipal? Principal => accessor.HttpContext?.User;

    public bool IsAuthenticated => Principal?.Identity?.IsAuthenticated == true;

    public Guid UserId =>
        Guid.TryParse(Principal?.FindFirstValue(DeskHubClaims.Subject), out var id)
            ? id
            : throw new InvalidOperationException("No hay un usuario autenticado.");

    public Role Role =>
        Enum.TryParse<Role>(Principal?.FindFirstValue(DeskHubClaims.Role), out var role)
            ? role
            : throw new InvalidOperationException("El token no tiene un rol válido.");

    public Guid? TenantId =>
        Guid.TryParse(Principal?.FindFirstValue(DeskHubClaims.TenantId), out var id) ? id : null;

    public bool HasPermission(string permission) =>
        IsAuthenticated
        && Enum.TryParse<Role>(Principal?.FindFirstValue(DeskHubClaims.Role), out var role)
        && RolePermissions.Has(role, permission);
}
