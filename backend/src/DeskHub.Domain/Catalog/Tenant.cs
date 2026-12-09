using DeskHub.Domain.Common;

namespace DeskHub.Domain.Catalog;

public enum TenantStatus
{
    Provisioning,
    Active,
    Suspended,
    Failed,
}

/// <summary>Datos del owner mientras el tenant se aprovisiona. Se borran al terminar.</summary>
public sealed record PendingOwner(string FullName, string Email, string PasswordHash);

/// <summary>Empresa cliente de la plataforma. Vive en el schema <c>catalog</c>.</summary>
public sealed class Tenant : Entity
{
    public const int NameMaxLength = 100;
    public const int ErrorMaxLength = 2000;
    public const int InitialCredentialVersion = 1;

    private Tenant()
    {
    }

    public string Slug { get; private set; } = null!;

    public string Name { get; private set; } = null!;

    public string SchemaName { get; private set; } = null!;

    public string DbUserName { get; private set; } = null!;

    /// <summary>Versión del secreto con el que se derivó la contraseña del usuario de base de datos.</summary>
    public int CredentialVersion { get; private set; }

    public TenantStatus Status { get; private set; }

    public string PlanCode { get; private set; } = null!;

    /// <summary>Última migración aplicada al schema del tenant.</summary>
    public string? SchemaVersion { get; private set; }

    public PendingOwner? PendingOwner { get; private set; }

    public string? LastError { get; private set; }

    public DateTimeOffset CreatedAt { get; private set; }

    public DateTimeOffset? ProvisionedAt { get; private set; }

    public static Tenant Register(string name, string slug, string planCode, PendingOwner owner, DateTimeOffset now)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        ArgumentNullException.ThrowIfNull(owner);

        if (TenantSlug.Validate(slug) is { } error)
        {
            throw new DomainException(error);
        }

        if (Plan.Find(planCode) is null)
        {
            throw new DomainException($"El plan '{planCode}' no existe.");
        }

        return new Tenant
        {
            Name = name.Trim(),
            Slug = slug,
            SchemaName = TenantSlug.ToSchemaName(slug),
            DbUserName = TenantSlug.ToDbUserName(slug),
            CredentialVersion = InitialCredentialVersion,
            Status = TenantStatus.Provisioning,
            PlanCode = planCode,
            PendingOwner = owner,
            CreatedAt = now,
        };
    }

    public void MarkProvisioned(string schemaVersion, DateTimeOffset now)
    {
        if (Status is not (TenantStatus.Provisioning or TenantStatus.Failed))
        {
            throw new DomainException("Solo se puede completar el aprovisionamiento de un tenant que se está aprovisionando.");
        }

        Status = TenantStatus.Active;
        SchemaVersion = schemaVersion;
        PendingOwner = null;
        LastError = null;
        ProvisionedAt = now;
    }

    /// <summary>Registra el error de un intento; el tenant sigue en aprovisionamiento hasta agotar los reintentos.</summary>
    public void RecordProvisioningError(string error) => LastError = Truncate(error);

    public void MarkProvisioningFailed(string error)
    {
        if (Status != TenantStatus.Provisioning)
        {
            return;
        }

        Status = TenantStatus.Failed;
        LastError = Truncate(error);
    }

    /// <summary>Permite reintentar un aprovisionamiento fallido.</summary>
    public void RetryProvisioning()
    {
        if (Status == TenantStatus.Failed)
        {
            Status = TenantStatus.Provisioning;
        }
    }

    public void UpdateSchemaVersion(string schemaVersion) => SchemaVersion = schemaVersion;

    private static string Truncate(string value) =>
        value.Length <= ErrorMaxLength ? value : value[..ErrorMaxLength];
}
