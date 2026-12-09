using DeskHub.Application.Abstractions;
using DeskHub.Domain.Catalog;
using DeskHub.Infrastructure.Persistence.Catalog;
using DeskHub.Infrastructure.Persistence.Tenants;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace DeskHub.Infrastructure.MultiTenancy;

/// <summary>
/// Aprovisiona un tenant: usuario contenido + schema (identidad admin), migraciones y datos iniciales
/// (identidad del tenant) y, al final, marca el tenant como activo en el catálogo.
/// Cada paso es idempotente, así que el job se puede reintentar.
/// </summary>
public sealed partial class TenantProvisioner(
    CatalogDbContext catalog,
    ITenantStore tenantStore,
    TenantConnectionFactory connections,
    TenantCredentials credentials,
    IOptions<DatabaseOptions> database,
    TimeProvider clock,
    ILogger<TenantProvisioner> logger)
{
    public async Task ProvisionAsync(Guid tenantId, CancellationToken cancellationToken)
    {
        var tenant = await catalog.Tenants.FirstOrDefaultAsync(t => t.Id == tenantId, cancellationToken);
        if (tenant is null)
        {
            LogTenantMissing(logger, tenantId);
            return;
        }

        if (tenant.Status == TenantStatus.Suspended)
        {
            return;
        }

        tenant.RetryProvisioning();
        LogProvisioning(logger, tenant.Slug);

        var info = ToInfo(tenant);
        await EnsureDatabaseObjectsAsync(info, cancellationToken);

        await using (var db = connections.CreateDbContext(info))
        {
            // Las migraciones corren con la identidad del tenant: el DDL sin schema cae en su schema.
            await db.Database.MigrateAsync(cancellationToken);
            await TenantDataSeeder.SeedAsync(db, tenant, clock.GetUtcNow(), cancellationToken);
        }

        var schemaVersion = TenantDbContext.LatestMigration
            ?? throw new InvalidOperationException("El modelo de tenant no tiene migraciones.");

        if (tenant.Status == TenantStatus.Active)
        {
            tenant.UpdateSchemaVersion(schemaVersion);
        }
        else
        {
            tenant.MarkProvisioned(schemaVersion, clock.GetUtcNow());
        }

        await catalog.SaveChangesAsync(cancellationToken);
        await tenantStore.InvalidateAsync(tenant.Slug, cancellationToken);
        LogProvisioned(logger, tenant.Slug, schemaVersion);
    }

    /// <summary>Registra el error de un intento. En el último intento el tenant pasa a <c>Failed</c>.</summary>
    public async Task RecordFailureAsync(Guid tenantId, Exception error, bool isFinalAttempt, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(error);

        catalog.ChangeTracker.Clear();
        var tenant = await catalog.Tenants.FirstOrDefaultAsync(t => t.Id == tenantId, cancellationToken);
        if (tenant is null)
        {
            return;
        }

        var message = $"{error.GetType().Name}: {error.Message}";
        if (isFinalAttempt)
        {
            tenant.MarkProvisioningFailed(message);
        }
        else
        {
            tenant.RecordProvisioningError(message);
        }

        await catalog.SaveChangesAsync(cancellationToken);
        await tenantStore.InvalidateAsync(tenant.Slug, cancellationToken);
        LogProvisioningFailed(logger, error, tenant.Slug, isFinalAttempt);
    }

    /// <summary>
    /// Crea el usuario contenido (o sincroniza su contraseña), el schema del que es dueño y los permisos
    /// para crear objetos. No recibe permisos sobre ningún otro schema.
    /// </summary>
    private async Task EnsureDatabaseObjectsAsync(TenantInfo tenant, CancellationToken cancellationToken)
    {
        // Defensa adicional: los nombres salen del slug validado, pero se vuelven a validar antes del DDL.
        if (TenantSlug.ToSchemaName(tenant.Slug) != tenant.SchemaName || TenantSlug.ToDbUserName(tenant.Slug) != tenant.DbUserName)
        {
            throw new InvalidOperationException("El schema o el usuario del tenant no coinciden con su slug.");
        }

        var password = credentials.DerivePassword(tenant.Id, tenant.CredentialVersion);

        await using var connection = new SqlConnection(database.Value.Admin);
        await connection.OpenAsync(cancellationToken);

        await DatabaseBootstrapper.ExecuteAsync(connection, """
            DECLARE @sql nvarchar(max) =
                CASE WHEN EXISTS (SELECT 1 FROM sys.database_principals WHERE name = @user) THEN N'ALTER' ELSE N'CREATE' END
                + N' USER ' + QUOTENAME(@user) + N' WITH PASSWORD = ' + QUOTENAME(@password, N'''') + N', DEFAULT_SCHEMA = ' + QUOTENAME(@schema) + N';';
            EXEC (@sql);

            IF SCHEMA_ID(@schema) IS NULL
            BEGIN
                SET @sql = N'CREATE SCHEMA ' + QUOTENAME(@schema) + N' AUTHORIZATION ' + QUOTENAME(@user) + N';';
                EXEC (@sql);
            END

            SET @sql = N'GRANT CREATE TABLE, CREATE VIEW, CREATE FUNCTION, CREATE PROCEDURE TO ' + QUOTENAME(@user) + N';';
            EXEC (@sql);
            """,
            cancellationToken,
            ("@user", tenant.DbUserName),
            ("@password", password),
            ("@schema", tenant.SchemaName));
    }

    internal static TenantInfo ToInfo(Tenant tenant) => new(
        tenant.Id, tenant.Slug, tenant.Name, tenant.SchemaName, tenant.DbUserName,
        tenant.CredentialVersion, tenant.Status, tenant.PlanCode, tenant.SchemaVersion);

    [LoggerMessage(Level = LogLevel.Warning, Message = "No existe el tenant {TenantId} a aprovisionar")]
    private static partial void LogTenantMissing(ILogger logger, Guid tenantId);

    [LoggerMessage(Level = LogLevel.Information, Message = "Aprovisionando el tenant {Slug}")]
    private static partial void LogProvisioning(ILogger logger, string slug);

    [LoggerMessage(Level = LogLevel.Information, Message = "Tenant {Slug} aprovisionado en la versión {SchemaVersion}")]
    private static partial void LogProvisioned(ILogger logger, string slug, string schemaVersion);

    [LoggerMessage(Level = LogLevel.Error, Message = "Falló el aprovisionamiento del tenant {Slug} (último intento: {IsFinalAttempt})")]
    private static partial void LogProvisioningFailed(ILogger logger, Exception exception, string slug, bool isFinalAttempt);
}
