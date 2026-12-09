using DeskHub.Api.Hosting;
using DeskHub.Application.Features.Platform;
using Mediator;

namespace DeskHub.Api.Endpoints;

/// <summary>Endpoints públicos de la plataforma: planes y registro de helpdesks. No requieren tenant.</summary>
public static class PlatformEndpoints
{
    public static IEndpointRouteBuilder MapPlatformEndpoints(this IEndpointRouteBuilder app)
    {
        var group = app.MapGroup("/api/platform").WithTags("Plataforma").AllowAnonymous();

        group.MapGet("/plans", async (ISender sender, CancellationToken ct) =>
                TypedResults.Ok(await sender.Send(new GetPlansQuery(), ct)))
            .WithName("GetPlans")
            .WithSummary("Planes disponibles");

        group.MapPost("/tenants", async (RegisterTenantCommand command, ISender sender, CancellationToken ct) =>
            {
                var status = await sender.Send(command, ct);
                return TypedResults.Accepted($"/api/platform/tenants/{status.Slug}/status", status);
            })
            .RequireRateLimiting(RateLimitingSetup.RegisterPolicy)
            .WithName("RegisterTenant")
            .WithSummary("Registra un helpdesk")
            .WithDescription("Crea el tenant y encola el aprovisionamiento de su schema. Consulte el estado en la URL del header Location.")
            .ProducesValidationProblem()
            .ProducesProblem(StatusCodes.Status409Conflict);

        group.MapGet("/tenants/{slug}/status", async (string slug, ISender sender, CancellationToken ct) =>
                TypedResults.Ok(await sender.Send(new GetTenantStatusQuery(slug), ct)))
            .WithName("GetTenantStatus")
            .WithSummary("Estado del aprovisionamiento")
            .ProducesProblem(StatusCodes.Status404NotFound);

        group.MapGet("/tenants/{slug}/availability", async (string slug, ISender sender, CancellationToken ct) =>
                TypedResults.Ok(await sender.Send(new CheckSlugAvailabilityQuery(slug), ct)))
            .WithName("CheckSlugAvailability")
            .WithSummary("Disponibilidad de un identificador");

        return app;
    }
}
