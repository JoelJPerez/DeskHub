using DeskHub.Domain.Catalog;

namespace DeskHub.Infrastructure.MultiTenancy;

public sealed record TenantResolution(string? Slug, string? Error)
{
    public static readonly TenantResolution None = new(null, null);
}

/// <summary>
/// Obtiene el slug del tenant: primero el subdominio del Host (<c>acme.localhost</c>),
/// luego el header <c>X-Tenant</c>. Si ambos vienen y no coinciden, es un error.
/// </summary>
public static class TenantHostResolver
{
    public const string HeaderName = "X-Tenant";

    public static TenantResolution Resolve(string? host, string? header, IEnumerable<string> baseDomains)
    {
        ArgumentNullException.ThrowIfNull(baseDomains);

        var fromHost = SlugFromHost(host, baseDomains);
        var fromHeader = string.IsNullOrWhiteSpace(header) ? null : TenantSlug.Normalize(header);

        if (fromHost is not null && fromHeader is not null && fromHost != fromHeader)
        {
            return new(null, "El subdominio y el header X-Tenant indican tenants distintos.");
        }

        var slug = fromHost ?? fromHeader;
        if (slug is null)
        {
            return TenantResolution.None;
        }

        return TenantSlug.IsValid(slug) ? new(slug, null) : new(null, "El identificador del tenant no es válido.");
    }

    /// <summary>Devuelve el subdominio inmediato de un dominio base, o null.</summary>
    public static string? SlugFromHost(string? host, IEnumerable<string> baseDomains)
    {
        ArgumentNullException.ThrowIfNull(baseDomains);

        if (string.IsNullOrWhiteSpace(host))
        {
            return null;
        }

        var hostname = host.Split(':', 2)[0].Trim().TrimEnd('.').ToLowerInvariant();

        foreach (var baseDomain in baseDomains)
        {
            var suffix = "." + baseDomain.Trim().TrimStart('.').ToLowerInvariant();
            if (hostname.Length > suffix.Length && hostname.EndsWith(suffix, StringComparison.Ordinal))
            {
                var label = hostname[..^suffix.Length];

                // Solo un nivel: "a.b.localhost" no es un tenant.
                return label.Contains('.', StringComparison.Ordinal) ? null : label;
            }
        }

        return null;
    }
}
