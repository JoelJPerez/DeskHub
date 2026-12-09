using System.Security.Cryptography;
using DeskHub.Application.Abstractions;
using DeskHub.Infrastructure.Persistence.Tenants;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace DeskHub.Infrastructure.MultiTenancy;

/// <summary>
/// Deriva la contraseña del usuario de base de datos de un tenant: HMAC-SHA256(secreto, tenantId).
/// La contraseña no se almacena en ningún lado (decisión D10).
/// </summary>
public sealed class TenantCredentials(IOptions<TenancyOptions> options)
{
    public int ActiveVersion => options.Value.ActiveCredentialVersion;

    public string DerivePassword(Guid tenantId, int version)
    {
        if (!options.Value.CredentialSecrets.TryGetValue(version, out var secret))
        {
            throw new InvalidOperationException($"No hay un secreto de credenciales con la versión {version}.");
        }

        var mac = HMACSHA256.HashData(System.Text.Encoding.UTF8.GetBytes(secret), tenantId.ToByteArray());

        // Prefijo y sufijo fijos garantizan la política de complejidad de SQL Server (mayúscula, minúscula y número).
        // Solo letras y números: evita problemas de escape en cadenas de conexión y en DDL.
        return "Dh" + Convert.ToHexStringLower(mac)[..40] + "9";
    }
}

/// <summary>Arma la cadena de conexión de un tenant con su propio usuario de base de datos.</summary>
public sealed class TenantConnectionFactory(IOptions<DatabaseOptions> database, TenantCredentials credentials)
{
    private const int MaxPoolSizePerTenant = 20;

    public string CreateConnectionString(TenantInfo tenant)
    {
        ArgumentNullException.ThrowIfNull(tenant);

        var builder = new SqlConnectionStringBuilder(database.Value.TenantTemplate)
        {
            IntegratedSecurity = false,
            UserID = tenant.DbUserName,
            Password = credentials.DerivePassword(tenant.Id, tenant.CredentialVersion),
            PersistSecurityInfo = false,
            ApplicationName = $"DeskHub:{tenant.Slug}",
            MaxPoolSize = MaxPoolSizePerTenant,
        };

        return builder.ConnectionString;
    }

    /// <summary>Crea un <see cref="TenantDbContext"/> fuera de un request (aprovisionamiento y migraciones).</summary>
    public TenantDbContext CreateDbContext(TenantInfo tenant) =>
        new(new DbContextOptionsBuilder<TenantDbContext>()
            .UseSqlServer(CreateConnectionString(tenant))
            .Options);
}
