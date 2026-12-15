using System.Threading.RateLimiting;
using DeskHub.Application.Abstractions;
using Microsoft.AspNetCore.RateLimiting;

namespace DeskHub.Api.Hosting;

public sealed class RateLimitingOptions
{
    public const string Section = "RateLimiting";

    public int LoginPerMinute { get; set; } = 10;

    public int RegisterPerHour { get; set; } = 5;
}

/// <summary>Límites por IP para el login, el registro de helpdesks y el registro de clientes (este último, por tenant + IP).</summary>
public static class RateLimitingSetup
{
    public const string LoginPolicy = "login";
    public const string RegisterPolicy = "register";
    public const string CustomerSignupPolicy = "customer-signup";

    public static IServiceCollection AddDeskHubRateLimiting(this IServiceCollection services, IConfiguration configuration)
    {
        var limits = configuration.GetSection(RateLimitingOptions.Section).Get<RateLimitingOptions>() ?? new();

        services.AddRateLimiter(options =>
        {
            options.RejectionStatusCode = StatusCodes.Status429TooManyRequests;
            options.OnRejected = async (context, ct) =>
            {
                if (context.Lease.TryGetMetadata(MetadataName.RetryAfter, out var retryAfter))
                {
                    context.HttpContext.Response.Headers.RetryAfter = ((int)Math.Ceiling(retryAfter.TotalSeconds)).ToString(System.Globalization.CultureInfo.InvariantCulture);
                }

                var problems = context.HttpContext.RequestServices.GetRequiredService<IProblemDetailsService>();
                await problems.WriteAsync(new ProblemDetailsContext
                {
                    HttpContext = context.HttpContext,
                    ProblemDetails =
                    {
                        Status = StatusCodes.Status429TooManyRequests,
                        Title = "Demasiadas solicitudes",
                        Detail = "Superó el límite de intentos. Espere un momento e intente de nuevo.",
                    },
                });
            };

            options.AddPolicy(LoginPolicy, http => FixedWindow(http, limits.LoginPerMinute, TimeSpan.FromMinutes(1)));
            options.AddPolicy(RegisterPolicy, http => FixedWindow(http, limits.RegisterPerHour, TimeSpan.FromHours(1)));

            // Mismo cupo que el registro de helpdesks, en una partición propia por tenant: registrarse en un
            // helpdesk no consume el cupo de otro ni el de crear helpdesks.
            options.AddPolicy(CustomerSignupPolicy, http => FixedWindow(http, limits.RegisterPerHour, TimeSpan.FromHours(1), TenantKey(http)));
        });

        return services;
    }

    private static RateLimitPartition<string> FixedWindow(HttpContext http, int permits, TimeSpan window, string scope = "") =>
        RateLimitPartition.GetFixedWindowLimiter(
            $"{scope}|{http.Connection.RemoteIpAddress?.ToString() ?? "desconocida"}",
            _ => new FixedWindowRateLimiterOptions { PermitLimit = permits, Window = window, QueueLimit = 0 });

    private static string TenantKey(HttpContext http)
    {
        var tenant = http.RequestServices.GetService<ITenantContext>();
        return tenant is { IsResolved: true } ? tenant.Tenant.Id.ToString() : "sin-tenant";
    }
}
