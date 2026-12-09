using DeskHub.Domain.Catalog;

namespace DeskHub.Application.Abstractions;

/// <summary>Instantánea del tenant tomada del catálogo (se cachea).</summary>
public sealed record TenantInfo(
    Guid Id,
    string Slug,
    string Name,
    string SchemaName,
    string DbUserName,
    int CredentialVersion,
    TenantStatus Status,
    string PlanCode,
    string? SchemaVersion);

/// <summary>Tenant del scope actual (request HTTP, invocación de SignalR o job).</summary>
public interface ITenantContext
{
    bool IsResolved { get; }

    /// <summary>El tenant resuelto. Lanza si el scope no tiene tenant.</summary>
    TenantInfo Tenant { get; }
}

/// <summary>Lectura de tenants del catálogo.</summary>
public interface ITenantStore
{
    /// <summary>Busca por slug pasando por la caché.</summary>
    Task<TenantInfo?> FindBySlugAsync(string slug, CancellationToken cancellationToken = default);

    /// <summary>Busca por Id directamente en el catálogo.</summary>
    Task<TenantInfo?> FindByIdAsync(Guid tenantId, CancellationToken cancellationToken = default);

    Task InvalidateAsync(string slug, CancellationToken cancellationToken = default);
}

/// <summary>Encola el aprovisionamiento del schema de un tenant recién registrado.</summary>
public interface ITenantProvisioningScheduler
{
    Task EnqueueAsync(Guid tenantId, CancellationToken cancellationToken = default);
}
