using DeskHub.Application.Abstractions;
using DeskHub.Domain.Catalog;
using DeskHub.Infrastructure.Persistence.Catalog;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Hybrid;

namespace DeskHub.Infrastructure.MultiTenancy;

/// <summary>Lectura de tenants del catálogo, con caché de 5 minutos por slug invalidada por tag.</summary>
public sealed class TenantStore(CatalogDbContext catalog, HybridCache cache) : ITenantStore
{
    private static readonly HybridCacheEntryOptions EntryOptions = new()
    {
        Expiration = TimeSpan.FromMinutes(5),
        LocalCacheExpiration = TimeSpan.FromMinutes(5),
    };

    public async Task<TenantInfo?> FindBySlugAsync(string slug, CancellationToken cancellationToken = default)
    {
        var normalized = TenantSlug.Normalize(slug);
        return await cache.GetOrCreateAsync(
            Key(normalized),
            (catalog, normalized),
            static async (state, ct) => await LoadAsync(state.catalog, t => t.Slug == state.normalized, ct),
            EntryOptions,
            [Tag(normalized)],
            cancellationToken);
    }

    public Task<TenantInfo?> FindByIdAsync(Guid tenantId, CancellationToken cancellationToken = default) =>
        LoadAsync(catalog, t => t.Id == tenantId, cancellationToken);

    public async Task InvalidateAsync(string slug, CancellationToken cancellationToken = default) =>
        await cache.RemoveByTagAsync(Tag(TenantSlug.Normalize(slug)), cancellationToken);

    private static async Task<TenantInfo?> LoadAsync(
        CatalogDbContext catalog,
        System.Linq.Expressions.Expression<Func<Tenant, bool>> predicate,
        CancellationToken cancellationToken) =>
        await catalog.Tenants
            .AsNoTracking()
            .Where(predicate)
            .Select(t => new TenantInfo(
                t.Id, t.Slug, t.Name, t.SchemaName, t.DbUserName, t.CredentialVersion, t.Status, t.PlanCode, t.SchemaVersion))
            .FirstOrDefaultAsync(cancellationToken);

    private static string Key(string slug) => $"tenant:slug:{slug}";

    private static string Tag(string slug) => $"tenant:{slug}";
}
