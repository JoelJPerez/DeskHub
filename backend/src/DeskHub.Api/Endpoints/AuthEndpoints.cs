using DeskHub.Api.Authorization;
using DeskHub.Api.Hosting;
using DeskHub.Application.Features.Auth;
using DeskHub.Domain.Users;
using Mediator;

namespace DeskHub.Api.Endpoints;

public sealed record LoginRequest(string Email, string Password);

public sealed record SessionResponse(string AccessToken, DateTimeOffset ExpiresAt, UserSummaryDto User);

/// <summary>Sesión dentro de un tenant. El refresh token viaja solo en una cookie httpOnly.</summary>
public static class AuthEndpoints
{
    public const string RefreshCookie = "deskhub_rt";
    private const string CookiePath = "/api/auth";

    public static IEndpointRouteBuilder MapAuthEndpoints(this IEndpointRouteBuilder app)
    {
        var auth = app.MapGroup("/api/auth").WithTags("Autenticación").AllowAnonymous();

        auth.MapPost("/login", async (LoginRequest request, HttpContext http, ISender sender, CancellationToken ct) =>
            {
                var result = await sender.Send(new LoginCommand(request.Email, request.Password), ct);
                return ToSession(http, result);
            })
            .RequireRateLimiting(RateLimitingSetup.LoginPolicy)
            .WithName("Login")
            .WithSummary("Inicia sesión en el helpdesk")
            .ProducesValidationProblem()
            .ProducesProblem(StatusCodes.Status401Unauthorized);

        auth.MapPost("/register", async (RegisterCustomerCommand command, HttpContext http, ISender sender, CancellationToken ct) =>
            {
                var result = await sender.Send(command, ct);
                var session = ToSession(http, result);
                return TypedResults.Created("/api/me", session.Value);
            })
            .RequireRateLimiting(RateLimitingSetup.CustomerSignupPolicy)
            .WithName("RegisterCustomer")
            .WithSummary("Registra un cliente en el helpdesk e inicia su sesión")
            .WithDescription("Solo si los ajustes del helpdesk permiten el registro de clientes.")
            .ProducesValidationProblem()
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status409Conflict)
            .ProducesProblem(StatusCodes.Status429TooManyRequests);

        auth.MapPost("/refresh", async (HttpContext http, ISender sender, CancellationToken ct) =>
            {
                var result = await sender.Send(new RefreshSessionCommand(http.Request.Cookies[RefreshCookie]), ct);
                return ToSession(http, result);
            })
            .WithName("RefreshSession")
            .WithSummary("Renueva el access token con la cookie de refresh")
            .ProducesProblem(StatusCodes.Status401Unauthorized);

        auth.MapPost("/logout", async (HttpContext http, ISender sender, CancellationToken ct) =>
            {
                await sender.Send(new LogoutCommand(http.Request.Cookies[RefreshCookie]), ct);
                http.Response.Cookies.Delete(RefreshCookie, CookieOptions(http, expires: null));
                return TypedResults.NoContent();
            })
            .WithName("Logout")
            .WithSummary("Cierra la sesión");

        app.MapGet("/api/me", async (ISender sender, CancellationToken ct) => TypedResults.Ok(await sender.Send(new GetMeQuery(), ct)))
            .RequireAuthorization()
            .WithTags("Autenticación")
            .WithName("GetMe")
            .WithSummary("Perfil y permisos del usuario autenticado")
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .ProducesProblem(StatusCodes.Status403Forbidden);

        app.MapPut("/api/me/availability", async (SetMyAvailabilityCommand command, ISender sender, CancellationToken ct) =>
            {
                await sender.Send(command, ct);
                return TypedResults.NoContent();
            })
            .RequirePermission(Permissions.Tickets.ViewAll)
            .WithTags("Autenticación")
            .WithName("SetMyAvailability")
            .WithSummary("Marca al agente como disponible o no para la asignación automática")
            .ProducesProblem(StatusCodes.Status422UnprocessableEntity);

        return app;
    }

    private static Microsoft.AspNetCore.Http.HttpResults.Ok<SessionResponse> ToSession(HttpContext http, AuthResult result)
    {
        http.Response.Cookies.Append(RefreshCookie, result.RefreshToken.Value, CookieOptions(http, result.RefreshToken.ExpiresAt));
        return TypedResults.Ok(new SessionResponse(result.AccessToken.Value, result.AccessToken.ExpiresAt, result.User));
    }

    private static CookieOptions CookieOptions(HttpContext http, DateTimeOffset? expires) => new()
    {
        HttpOnly = true,
        Secure = http.Request.IsHttps,
        SameSite = SameSiteMode.Strict,
        Path = CookiePath,
        Expires = expires,
        IsEssential = true,
    };
}
