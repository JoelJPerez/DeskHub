using System.ComponentModel.DataAnnotations;

namespace DeskHub.Infrastructure.MultiTenancy;

/// <summary>Cadenas de conexión (sección <c>ConnectionStrings</c>).</summary>
public sealed class DatabaseOptions
{
    public const string Section = "ConnectionStrings";

    /// <summary>Identidad administradora: bootstrap, migraciones del catálogo y aprovisionamiento. Nunca atiende requests.</summary>
    [Required(ErrorMessage = "Falta ConnectionStrings:Admin.")]
    public string Admin { get; set; } = string.Empty;

    /// <summary>Usuario <c>deskhub_app</c>: catálogo y Hangfire, sin acceso a los schemas de tenants.</summary>
    [Required(ErrorMessage = "Falta ConnectionStrings:Catalog.")]
    public string Catalog { get; set; } = string.Empty;

    /// <summary>Servidor, base de datos y cifrado; el usuario y la contraseña se agregan por tenant.</summary>
    [Required(ErrorMessage = "Falta ConnectionStrings:TenantTemplate.")]
    public string TenantTemplate { get; set; } = string.Empty;
}

/// <summary>Opciones de multi-tenancy (sección <c>Tenancy</c>).</summary>
public sealed class TenancyOptions
{
    public const string Section = "Tenancy";
    public const int MinSecretLength = 32;

    /// <summary>Dominios base para resolver el tenant por subdominio, por ejemplo <c>localhost</c>.</summary>
    public IList<string> BaseDomains { get; } = [];

    /// <summary>
    /// Secretos versionados para derivar las contraseñas de los usuarios de base de datos de los tenants.
    /// Varias versiones conviven durante una rotación (runbook D10).
    /// </summary>
    public IDictionary<int, string> CredentialSecrets { get; } = new Dictionary<int, string>();

    /// <summary>Versión con la que se aprovisionan y rotan los tenants.</summary>
    public int ActiveCredentialVersion { get; set; } = 1;

    public IEnumerable<string> Validate()
    {
        if (CredentialSecrets.Count == 0)
        {
            yield return "Falta Tenancy:CredentialSecrets.";
        }

        foreach (var (version, secret) in CredentialSecrets)
        {
            if (string.IsNullOrWhiteSpace(secret) || secret.Length < MinSecretLength)
            {
                yield return $"El secreto Tenancy:CredentialSecrets:{version} debe tener al menos {MinSecretLength} caracteres.";
            }
        }

        if (!CredentialSecrets.ContainsKey(ActiveCredentialVersion))
        {
            yield return $"Tenancy:ActiveCredentialVersion ({ActiveCredentialVersion}) no tiene un secreto configurado.";
        }
    }
}
