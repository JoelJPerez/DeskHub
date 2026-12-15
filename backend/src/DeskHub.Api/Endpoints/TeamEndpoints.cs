using DeskHub.Api.Authorization;
using DeskHub.Application.Features.Teams;
using DeskHub.Domain.Users;
using Mediator;

namespace DeskHub.Api.Endpoints;

public sealed record TeamRequest(string Name, string? Description, bool AutoAssign);

public sealed record AddTeamMemberRequest(Guid UserId);

/// <summary>Equipos y sus miembros.</summary>
public static class TeamEndpoints
{
    public static IEndpointRouteBuilder MapTeamEndpoints(this IEndpointRouteBuilder app)
    {
        var teams = app.MapGroup("/api/teams").WithTags("Equipos");

        teams.MapGet("/", async (ISender sender, CancellationToken ct) => TypedResults.Ok(await sender.Send(new ListTeamsQuery(), ct)))
            .RequirePermission(Permissions.Tickets.ViewAll)
            .WithName("ListTeams")
            .WithSummary("Lista los equipos con sus miembros y su disponibilidad");

        teams.MapPost("/", async (TeamRequest request, ISender sender, CancellationToken ct) =>
            {
                var team = await sender.Send(new CreateTeamCommand(request.Name, request.Description, request.AutoAssign), ct);
                return TypedResults.Created($"/api/teams/{team.Id}", team);
            })
            .RequirePermission(Permissions.TeamsManage)
            .WithName("CreateTeam")
            .WithSummary("Crea un equipo")
            .WithDescription("La asignación automática (autoAssign) exige un plan con round-robin.")
            .ProducesValidationProblem()
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status409Conflict);

        teams.MapPut("/{id:guid}", async (Guid id, TeamRequest request, ISender sender, CancellationToken ct) =>
                TypedResults.Ok(await sender.Send(new UpdateTeamCommand(id, request.Name, request.Description, request.AutoAssign), ct)))
            .RequirePermission(Permissions.TeamsManage)
            .WithName("UpdateTeam")
            .WithSummary("Actualiza un equipo")
            .ProducesValidationProblem()
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict);

        teams.MapDelete("/{id:guid}", async (Guid id, ISender sender, CancellationToken ct) =>
            {
                await sender.Send(new DeleteTeamCommand(id), ct);
                return TypedResults.NoContent();
            })
            .RequirePermission(Permissions.TeamsManage)
            .WithName("DeleteTeam")
            .WithSummary("Borra un equipo sin tickets (no el equipo por defecto)")
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status422UnprocessableEntity);

        teams.MapPost("/{id:guid}/members", async (Guid id, AddTeamMemberRequest request, ISender sender, CancellationToken ct) =>
            {
                await sender.Send(new AddTeamMemberCommand(id, request.UserId), ct);
                return TypedResults.NoContent();
            })
            .RequirePermission(Permissions.TeamsManage)
            .WithName("AddTeamMember")
            .WithSummary("Agrega un agente al equipo")
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status422UnprocessableEntity);

        teams.MapDelete("/{id:guid}/members/{userId:guid}", async (Guid id, Guid userId, ISender sender, CancellationToken ct) =>
            {
                await sender.Send(new RemoveTeamMemberCommand(id, userId), ct);
                return TypedResults.NoContent();
            })
            .RequirePermission(Permissions.TeamsManage)
            .WithName("RemoveTeamMember")
            .WithSummary("Quita a un agente del equipo")
            .ProducesProblem(StatusCodes.Status404NotFound);

        return app;
    }
}
