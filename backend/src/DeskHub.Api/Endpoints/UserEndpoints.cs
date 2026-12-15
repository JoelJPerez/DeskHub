using DeskHub.Api.Authorization;
using DeskHub.Application.Common;
using DeskHub.Application.Features.Settings;
using DeskHub.Application.Features.Users;
using DeskHub.Domain.Users;
using Mediator;

namespace DeskHub.Api.Endpoints;

public sealed record UpdateUserRequest(string? FullName, Role? Role, bool? IsActive);

/// <summary>Administración de usuarios y ajustes del helpdesk.</summary>
public static class UserEndpoints
{
    public static IEndpointRouteBuilder MapUserEndpoints(this IEndpointRouteBuilder app)
    {
        var users = app.MapGroup("/api/users").WithTags("Usuarios");

        users.MapGet("/", async (string? role, bool? isActive, string? q, int? page, int? pageSize, ISender sender, CancellationToken ct) =>
                TypedResults.Ok(await sender.Send(
                    new ListUsersQuery(
                        QueryValues.Enum<Role>(role, "role"), isActive, q, page ?? 1, pageSize ?? Paging.DefaultPageSize),
                    ct)))
            .RequirePermission(Permissions.UsersManage)
            .WithName("ListUsers")
            .WithSummary("Lista los usuarios del helpdesk")
            .ProducesValidationProblem();

        users.MapPost("/", async (CreateUserCommand command, ISender sender, CancellationToken ct) =>
            {
                var user = await sender.Send(command, ct);
                return TypedResults.Created($"/api/users/{user.Id}", user);
            })
            .RequirePermission(Permissions.UsersManage)
            .WithName("CreateUser")
            .WithSummary("Crea un agente, cliente o administrador")
            .WithDescription("Crear un Admin exige ser Owner. El rol Owner no se puede otorgar.")
            .ProducesValidationProblem()
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status409Conflict)
            .ProducesProblem(StatusCodes.Status422UnprocessableEntity);

        users.MapPatch("/{id:guid}", async (Guid id, UpdateUserRequest request, ISender sender, CancellationToken ct) =>
                TypedResults.Ok(await sender.Send(new UpdateUserCommand(id, request.FullName, request.Role, request.IsActive), ct)))
            .RequirePermission(Permissions.UsersManage)
            .WithName("UpdateUser")
            .WithSummary("Renombra, cambia el rol o activa/desactiva un usuario")
            .WithDescription("Cambiar el rol o desactivar revoca las sesiones (refresh tokens) del usuario.")
            .ProducesValidationProblem()
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status422UnprocessableEntity);

        users.MapGet("/lookup", async (string? kind, string? q, ISender sender, CancellationToken ct) =>
                TypedResults.Ok(await sender.Send(
                    new LookupUsersQuery(QueryValues.Enum<UserLookupKind>(kind, "kind") ?? UserLookupKind.Agents, q), ct)))
            .RequirePermission(Permissions.Tickets.ViewAll)
            .WithName("LookupUsers")
            .WithSummary("Busca agentes o clientes activos (máximo 20)")
            .ProducesValidationProblem();

        var settings = app.MapGroup("/api/settings").WithTags("Ajustes").RequirePermission(Permissions.SettingsManage);

        settings.MapGet("/", async (ISender sender, CancellationToken ct) => TypedResults.Ok(await sender.Send(new GetSettingsQuery(), ct)))
            .WithName("GetSettings")
            .WithSummary("Ajustes del helpdesk");

        settings.MapPut("/", async (UpdateSettingsCommand command, ISender sender, CancellationToken ct) =>
                TypedResults.Ok(await sender.Send(command, ct)))
            .WithName("UpdateSettings")
            .WithSummary("Actualiza los ajustes del helpdesk")
            .ProducesValidationProblem()
            .ProducesProblem(StatusCodes.Status422UnprocessableEntity);

        return app;
    }
}
