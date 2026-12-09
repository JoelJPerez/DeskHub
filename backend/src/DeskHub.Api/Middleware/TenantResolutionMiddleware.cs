using DeskHub.Application.Abstractions;
using DeskHub.Domain.Catalog;
using DeskHub.Infrastructure.MultiTenancy;
using DeskHub.Infrastructure.Persistence.Tenants;
using Microsoft.Extensions.Options;
using Serilog.Context;

namespace DeskHub.Api.Middleware;

/// <summary>
/// Resuelve el tenant del request (subdominio o header X-Tenant), valida su estado y lo fija en el scope.
/// Los endpoints de plataforma, health checks, Hangfire y la documentación no requieren tenant.
/// </summary>
public sealed class TenantResolutionMiddleware(RequestDelegate next, IOptions<TenancyOptions> options)
{
    public async Task InvokeAsync(
        HttpContext context,
        ITenantStore store,
        ITenantContextSetter tenantContext,
        IProblemDetailsService problems)
    {
        ArgumentNullException.ThrowIfNull(context);

        if (!RequiresTenant(context.Request.Path))
        {
            await next(context);
            return;
        }

        var resolution = TenantHostResolver.Resolve(
            context.Request.Host.Host,
            context.Request.Headers[TenantHostResolver.HeaderName],
            options.Value.BaseDomains);

        if (resolution.Error is not null)
        {
            await WriteProblemAsync(context, problems, StatusCodes.Status400BadRequest, "Tenant inválido", resolution.Error);
            return;
        }

        if (resolution.Slug is null)
        {
            await WriteProblemAsync(context, problems, StatusCodes.Status400BadRequest, "Tenant requerido",
                "Indique el helpdesk con el subdominio (acme.localhost) o con el header X-Tenant.");
            return;
        }

        var tenant = await store.FindBySlugAsync(resolution.Slug, context.RequestAborted);
        if (tenant is null)
        {
            await WriteProblemAsync(context, problems, StatusCodes.Status404NotFound, "Tenant no encontrado",
                $"No existe un helpdesk con el identificador '{resolution.Slug}'.");
            return;
        }

        if (Unavailable(tenant) is { } unavailable)
        {
            if (unavailable.Status == StatusCodes.Status503ServiceUnavailable)
            {
                context.Response.Headers.RetryAfter = "5";
            }

            await WriteProblemAsync(context, problems, unavailable.Status, unavailable.Title, unavailable.Detail);
            return;
        }

        tenantContext.SetTenant(tenant);

        using (LogContext.PushProperty("TenantId", tenant.Id))
        using (LogContext.PushProperty("Tenant", tenant.Slug))
        {
            await next(context);
        }
    }

    private static bool RequiresTenant(PathString path) =>
        (path.StartsWithSegments("/api") && !path.StartsWithSegments("/api/platform"))
        || path.StartsWithSegments("/hubs");

    private static (int Status, string Title, string Detail)? Unavailable(TenantInfo tenant) => tenant.Status switch
    {
        TenantStatus.Provisioning => (StatusCodes.Status503ServiceUnavailable, "Helpdesk en preparación",
            "Estamos preparando este helpdesk. Intente de nuevo en unos segundos."),
        TenantStatus.Suspended => (StatusCodes.Status403Forbidden, "Helpdesk suspendido", "Este helpdesk está suspendido."),
        TenantStatus.Failed => (StatusCodes.Status503ServiceUnavailable, "Helpdesk no disponible",
            "Este helpdesk no está disponible por mantenimiento."),
        TenantStatus.Active when tenant.SchemaVersion != TenantDbContext.LatestMigration => (StatusCodes.Status503ServiceUnavailable,
            "Helpdesk en mantenimiento", "Este helpdesk se está actualizando. Intente de nuevo en unos minutos."),
        _ => null,
    };

    private static async Task WriteProblemAsync(HttpContext context, IProblemDetailsService problems, int status, string title, string detail)
    {
        context.Response.StatusCode = status;
        await problems.WriteAsync(new ProblemDetailsContext
        {
            HttpContext = context,
            ProblemDetails = { Status = status, Title = title, Detail = detail },
        });
    }
}
