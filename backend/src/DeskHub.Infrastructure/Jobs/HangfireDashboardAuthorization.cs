using System.Security.Cryptography;
using System.Text;
using Hangfire.Dashboard;

namespace DeskHub.Infrastructure.Jobs;

public sealed class HangfireDashboardOptions
{
    public const string Section = "Hangfire:Dashboard";

    public string? Username { get; set; }

    public string? Password { get; set; }

    /// <summary>Sin credenciales configuradas el dashboard no se publica.</summary>
    public bool IsConfigured => !string.IsNullOrWhiteSpace(Username) && !string.IsNullOrWhiteSpace(Password);
}

/// <summary>Protege el dashboard de Hangfire con Basic Auth (credenciales de configuración).</summary>
public sealed class HangfireDashboardAuthorization(HangfireDashboardOptions options) : IDashboardAuthorizationFilter
{
    public bool Authorize(DashboardContext context)
    {
        ArgumentNullException.ThrowIfNull(context);
        var http = context.GetHttpContext();

        if (IsAuthorized(http.Request.Headers.Authorization.ToString()))
        {
            return true;
        }

        http.Response.Headers.WWWAuthenticate = "Basic realm=\"DeskHub Jobs\", charset=\"UTF-8\"";
        return false;
    }

    private bool IsAuthorized(string header)
    {
        if (!options.IsConfigured || !header.StartsWith("Basic ", StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        string decoded;
        try
        {
            decoded = Encoding.UTF8.GetString(Convert.FromBase64String(header["Basic ".Length..].Trim()));
        }
        catch (FormatException)
        {
            return false;
        }

        var separator = decoded.IndexOf(':', StringComparison.Ordinal);
        if (separator < 0)
        {
            return false;
        }

        // Comparación en tiempo constante para no filtrar información por tiempos de respuesta.
        return FixedEquals(decoded[..separator], options.Username!) & FixedEquals(decoded[(separator + 1)..], options.Password!);
    }

    private static bool FixedEquals(string a, string b) =>
        CryptographicOperations.FixedTimeEquals(SHA256.HashData(Encoding.UTF8.GetBytes(a)), SHA256.HashData(Encoding.UTF8.GetBytes(b)));
}
