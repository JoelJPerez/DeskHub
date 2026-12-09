using DeskHub.Domain.Catalog;
using DeskHub.Infrastructure.Persistence.Catalog;
using DeskHub.Infrastructure.Persistence.Tenants;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace DeskHub.Infrastructure.MultiTenancy;

public sealed record MigrationReport(int TenantsMigrated, IReadOnlyList<string> FailedTenants);

/// <summary>
/// Comando <c>migrate</c>: bootstrap de la base de datos, migraciones del catálogo y de Hangfire
/// (identidad admin) y migraciones de cada tenant activo con su propia identidad.
/// Un tenant que falla no bloquea al resto: queda con su versión anterior y la API le responde 503.
/// </summary>
public sealed partial class TenantMigrator(
    DatabaseBootstrapper bootstrapper,
    TenantConnectionFactory connections,
    IOptions<DatabaseOptions> database,
    ILogger<TenantMigrator> logger)
{
    public async Task<MigrationReport> MigrateAllAsync(CancellationToken cancellationToken)
    {
        await bootstrapper.EnsureDatabaseAsync(cancellationToken);

        await using var catalog = CreateAdminCatalog();
        await catalog.Database.MigrateAsync(cancellationToken);
        await bootstrapper.InstallHangfireAsync(cancellationToken);

        var latest = TenantDbContext.LatestMigration;
        var tenants = await catalog.Tenants.Where(t => t.Status == TenantStatus.Active).ToListAsync(cancellationToken);
        var failed = new List<string>();
        var migrated = 0;

        foreach (var tenant in tenants)
        {
            try
            {
                await using (var db = connections.CreateDbContext(TenantProvisioner.ToInfo(tenant)))
                {
                    await db.Database.MigrateAsync(cancellationToken);
                }

                if (latest is not null && tenant.SchemaVersion != latest)
                {
                    tenant.UpdateSchemaVersion(latest);
                }

                migrated++;
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                failed.Add(tenant.Slug);
                LogTenantMigrationFailed(logger, ex, tenant.Slug);
            }
        }

        await catalog.SaveChangesAsync(cancellationToken);
        LogMigrationFinished(logger, migrated, failed.Count);
        return new MigrationReport(migrated, failed);
    }

    private CatalogDbContext CreateAdminCatalog() =>
        new(new DbContextOptionsBuilder<CatalogDbContext>()
            .UseSqlServer(database.Value.Admin, CatalogDbContext.ConfigureSqlServer)
            .Options);

    [LoggerMessage(Level = LogLevel.Error, Message = "Falló la migración del tenant {Slug}")]
    private static partial void LogTenantMigrationFailed(ILogger logger, Exception exception, string slug);

    [LoggerMessage(Level = LogLevel.Information, Message = "Migración terminada: {Migrated} tenants al día, {Failed} con error")]
    private static partial void LogMigrationFinished(ILogger logger, int migrated, int failed);
}
