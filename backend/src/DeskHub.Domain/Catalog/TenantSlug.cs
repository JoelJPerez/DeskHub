using System.Text.RegularExpressions;

namespace DeskHub.Domain.Catalog;

/// <summary>
/// Reglas del identificador del tenant. El slug aparece en el subdominio y, transformado,
/// en el nombre del schema y del usuario de base de datos, así que se valida de forma estricta.
/// </summary>
public static partial class TenantSlug
{
    public const int MinLength = 3;
    public const int MaxLength = 30;

    private static readonly HashSet<string> Reserved = new(StringComparer.Ordinal)
    {
        "admin", "api", "app", "assets", "catalog", "cdn", "dbo", "deskhub", "docs", "guest",
        "hangfire", "help", "localhost", "mail", "ops", "platform", "public", "root", "scalar",
        "static", "status", "support", "sys", "test", "www",
    };

    [GeneratedRegex("^[a-z][a-z0-9-]{1,28}[a-z0-9]$", RegexOptions.CultureInvariant)]
    private static partial Regex Pattern();

    /// <summary>Normaliza lo que escribe el usuario: sin espacios a los lados y en minúsculas.</summary>
    public static string Normalize(string? value) => (value ?? string.Empty).Trim().ToLowerInvariant();

    /// <summary>Devuelve null si el slug es válido, o el motivo en español si no lo es.</summary>
    public static string? Validate(string slug)
    {
        if (slug.Length is < MinLength or > MaxLength)
        {
            return $"El identificador debe tener entre {MinLength} y {MaxLength} caracteres.";
        }

        if (!Pattern().IsMatch(slug) || slug.Contains("--", StringComparison.Ordinal))
        {
            return "El identificador solo admite letras minúsculas, números y guiones simples; debe empezar con una letra y no terminar en guion.";
        }

        if (Reserved.Contains(slug))
        {
            return $"El identificador '{slug}' está reservado.";
        }

        return null;
    }

    public static bool IsValid(string slug) => Validate(slug) is null;

    /// <summary>Schema de SQL Server del tenant. Los guiones pasan a guion bajo (el slug no admite guiones bajos, así que no hay colisiones).</summary>
    public static string ToSchemaName(string slug) => "tenant_" + slug.Replace('-', '_');

    /// <summary>Usuario contenido de base de datos dueño del schema del tenant.</summary>
    public static string ToDbUserName(string slug) => ToSchemaName(slug) + "_user";
}
