using DeskHub.Api.Authorization;
using DeskHub.Application.Features.Tickets;
using DeskHub.Application.Features.Views;
using DeskHub.Domain.Users;
using Mediator;

namespace DeskHub.Api.Endpoints;

public sealed record CreateViewRequest(string Name, TicketFilter? Filters, string? Sort, bool IsShared = false);

public sealed record UpdateViewRequest(string Name, TicketFilter? Filters, string? Sort);

/// <summary>Vistas guardadas de la bandeja: personales y compartidas.</summary>
public static class ViewEndpoints
{
    public static IEndpointRouteBuilder MapViewEndpoints(this IEndpointRouteBuilder app)
    {
        var views = app.MapGroup("/api/views").WithTags("Vistas").RequirePermission(Permissions.Views.ManageOwn);

        views.MapGet("/", async (ISender sender, CancellationToken ct) => TypedResults.Ok(await sender.Send(new ListViewsQuery(), ct)))
            .WithName("ListViews")
            .WithSummary("Vistas personales propias y vistas compartidas");

        views.MapPost("/", async (CreateViewRequest request, ISender sender, CancellationToken ct) =>
            {
                var view = await sender.Send(new CreateViewCommand(request.Name, request.Filters ?? TicketFilter.Empty, request.Sort, request.IsShared), ct);
                return TypedResults.Created($"/api/views/{view.Id}", view);
            })
            .WithName("CreateView")
            .WithSummary("Guarda una vista de la bandeja")
            .WithDescription("Una vista compartida exige views.manage.shared y un plan con vistas compartidas.")
            .ProducesValidationProblem()
            .ProducesProblem(StatusCodes.Status403Forbidden);

        views.MapPut("/{id:guid}", async (Guid id, UpdateViewRequest request, ISender sender, CancellationToken ct) =>
                TypedResults.Ok(await sender.Send(new UpdateViewCommand(id, request.Name, request.Filters ?? TicketFilter.Empty, request.Sort), ct)))
            .WithName("UpdateView")
            .WithSummary("Actualiza una vista guardada")
            .ProducesValidationProblem()
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status404NotFound);

        views.MapDelete("/{id:guid}", async (Guid id, ISender sender, CancellationToken ct) =>
            {
                await sender.Send(new DeleteViewCommand(id), ct);
                return TypedResults.NoContent();
            })
            .WithName("DeleteView")
            .WithSummary("Borra una vista guardada")
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status404NotFound);

        return app;
    }
}
