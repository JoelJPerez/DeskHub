using DeskHub.Api.Authorization;
using DeskHub.Application.Common;
using DeskHub.Application.Features.Tickets;
using DeskHub.Domain.Sla;
using DeskHub.Domain.Tickets;
using DeskHub.Domain.Users;
using Mediator;

namespace DeskHub.Api.Endpoints;

public sealed record UpdateTicketRequest(TicketPriority? Priority, IReadOnlyList<string>? Tags, Guid? TeamId);

public sealed record ChangeStatusRequest(TicketStatus Status);

/// <summary>Tickets: bandeja, detalle, alta, edición y flujo de estados.</summary>
public static class TicketEndpoints
{
    public static IEndpointRouteBuilder MapTicketEndpoints(this IEndpointRouteBuilder app)
    {
        var tickets = app.MapGroup("/api/tickets").WithTags("Tickets");

        tickets.MapGet("/", async (
                string[]? status,
                string[]? priority,
                string? assignee,
                Guid? teamId,
                string[]? tags,
                string? q,
                string? sla,
                string? sort,
                Guid? viewId,
                int? page,
                int? pageSize,
                ISender sender,
                CancellationToken ct) =>
            {
                var filter = new TicketFilter(
                    QueryValues.Enums<TicketStatus>(status, "status"),
                    QueryValues.Enums<TicketPriority>(priority, "priority"),
                    QueryValues.Enum<AssigneeFilter>(assignee, "assignee") ?? AssigneeFilter.Any,
                    teamId,
                    tags?.SelectMany(t => t.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)).ToList(),
                    q,
                    QueryValues.Enum<SlaStatus>(sla, "sla"));
                return TypedResults.Ok(await sender.Send(new ListTicketsQuery(filter, sort, viewId, page ?? 1, pageSize ?? Paging.DefaultPageSize), ct));
            })
            .RequirePermission(Permissions.Tickets.ViewOwn)
            .WithName("ListTickets")
            .WithSummary("Bandeja de tickets con filtros, orden y paginación")
            .WithDescription(
                "Filtros: status y priority (varios, separados por coma), assignee (any|me|none), teamId, tags (todos deben coincidir), " +
                "q (asunto, descripción o número) y sla (onTrack|atRisk|breached|met|paused). Orden: number, createdAt, updatedAt, priority o status, " +
                "con '-' para descendente (por defecto -updatedAt). Con viewId se aplican los filtros y el orden de esa vista guardada. " +
                "Un cliente solo ve sus tickets y los filtros de agente se ignoran.")
            .ProducesValidationProblem();

        tickets.MapGet("/{id:guid}", async (Guid id, ISender sender, CancellationToken ct) =>
                TypedResults.Ok(await sender.Send(new GetTicketQuery(id), ct)))
            .RequirePermission(Permissions.Tickets.ViewOwn)
            .WithName("GetTicket")
            .WithSummary("Detalle del ticket con comentarios y adjuntos visibles")
            .ProducesProblem(StatusCodes.Status404NotFound);

        tickets.MapPost("/", async (CreateTicketCommand command, ISender sender, CancellationToken ct) =>
            {
                var ticket = await sender.Send(command, ct);
                return TypedResults.Created($"/api/tickets/{ticket.Id}", ticket);
            })
            .RequirePermission(Permissions.Tickets.Create)
            .WithName("CreateTicket")
            .WithSummary("Crea un ticket")
            .WithDescription("requesterId, priority, teamId y tags son campos de agente. Sin teamId, el ticket entra al equipo por defecto.")
            .ProducesValidationProblem()
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status422UnprocessableEntity);

        tickets.MapPatch("/{id:guid}", async (Guid id, UpdateTicketRequest request, ISender sender, CancellationToken ct) =>
                TypedResults.Ok(await sender.Send(new UpdateTicketCommand(id, request.Priority, request.Tags, request.TeamId), ct)))
            .RequirePermission(Permissions.Tickets.Update)
            .WithName("UpdateTicket")
            .WithSummary("Cambia la prioridad, los tags o el equipo")
            .ProducesValidationProblem()
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict)
            .ProducesProblem(StatusCodes.Status422UnprocessableEntity);

        tickets.MapPost("/{id:guid}/status", async (Guid id, ChangeStatusRequest request, ISender sender, CancellationToken ct) =>
                TypedResults.Ok(await sender.Send(new ChangeTicketStatusCommand(id, request.Status), ct)))
            .RequirePermission(Permissions.Tickets.Update)
            .WithName("ChangeTicketStatus")
            .WithSummary("Cambia el estado del ticket")
            .WithDescription("Flujo: New → Open/Pending/Resolved; Open ↔ Pending; Open/Pending → Resolved; Resolved → Open/Closed.")
            .ProducesValidationProblem()
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict)
            .ProducesProblem(StatusCodes.Status422UnprocessableEntity);

        tickets.MapPost("/{id:guid}/assign", async (Guid id, AssignTicketRequest request, ISender sender, CancellationToken ct) =>
                TypedResults.Ok(await sender.Send(new AssignTicketCommand(id, request.AssigneeId, request.Auto), ct)))
            .RequirePermission(Permissions.Tickets.Assign)
            .WithName("AssignTicket")
            .WithSummary("Asigna, reasigna o desasigna el ticket")
            .WithDescription("Con assigneeId asigna a ese agente; con assigneeId null desasigna; con auto=true usa el round-robin del equipo (plan Pro o Enterprise).")
            .ProducesValidationProblem()
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status422UnprocessableEntity);

        tickets.MapPost("/{id:guid}/comments", async (Guid id, AddCommentRequest request, ISender sender, CancellationToken ct) =>
            {
                var comment = await sender.Send(new AddCommentCommand(id, request.Body, request.IsInternal), ct);
                return TypedResults.Created($"/api/tickets/{id}", comment);
            })
            .RequirePermission(Permissions.Comments.Public)
            .WithName("AddComment")
            .WithSummary("Agrega una respuesta pública o una nota interna")
            .WithDescription("isInternal exige el permiso comments.internal. La primera respuesta pública de un agente abre el ticket.")
            .ProducesValidationProblem()
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status422UnprocessableEntity);

        tickets.MapGet("/{id:guid}/activity", async (Guid id, ISender sender, CancellationToken ct) =>
                TypedResults.Ok(await sender.Send(new GetTicketActivityQuery(id), ct)))
            .RequirePermission(Permissions.Tickets.ViewAll)
            .WithName("GetTicketActivity")
            .WithSummary("Timeline de actividad del ticket")
            .ProducesProblem(StatusCodes.Status404NotFound);

        return app;
    }
}

public sealed record AddCommentRequest(string Body, bool IsInternal = false);

public sealed record AssignTicketRequest(Guid? AssigneeId, bool Auto = false);
