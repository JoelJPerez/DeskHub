using System.Text.RegularExpressions;
using Hangfire.SqlServer;
using Microsoft.Data.SqlClient;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace DeskHub.Infrastructure.MultiTenancy;

/// <summary>
/// Prepara la base de datos con la identidad admin: autenticación contenida, base de datos
/// <c>CONTAINMENT = PARTIAL</c>, schemas <c>catalog</c> y <c>HangFire</c>, el usuario <c>deskhub_app</c>
/// y el schema de Hangfire. Es idempotente.
/// </summary>
public sealed partial class DatabaseBootstrapper(IOptions<DatabaseOptions> options, ILogger<DatabaseBootstrapper> logger)
{
    public const string HangfireSchema = "HangFire";

    [GeneratedRegex("^[A-Za-z_][A-Za-z0-9_]{0,63}$", RegexOptions.CultureInvariant)]
    private static partial Regex SafeIdentifier();

    public async Task EnsureDatabaseAsync(CancellationToken cancellationToken)
    {
        var admin = new SqlConnectionStringBuilder(options.Value.Admin);
        var databaseName = admin.InitialCatalog;
        if (string.IsNullOrWhiteSpace(databaseName))
        {
            throw new InvalidOperationException("ConnectionStrings:Admin debe indicar la base de datos (Initial Catalog).");
        }

        var master = new SqlConnectionStringBuilder(options.Value.Admin) { InitialCatalog = "master" };
        await using (var connection = new SqlConnection(master.ConnectionString))
        {
            await connection.OpenAsync(cancellationToken);

            await ExecuteAsync(connection, """
                IF (SELECT CAST(value_in_use AS int) FROM sys.configurations WHERE name = 'contained database authentication') = 0
                BEGIN
                    EXEC sp_configure 'contained database authentication', 1;
                    RECONFIGURE;
                END
                """, cancellationToken);

            await ExecuteAsync(connection, """
                IF DB_ID(@database) IS NULL
                BEGIN
                    DECLARE @sql nvarchar(max) = N'CREATE DATABASE ' + QUOTENAME(@database) + N' CONTAINMENT = PARTIAL';
                    EXEC (@sql);
                END
                """, cancellationToken, ("@database", databaseName));
        }

        await using (var connection = new SqlConnection(admin.ConnectionString))
        {
            await connection.OpenAsync(cancellationToken);

            await ExecuteAsync(connection, """
                IF SCHEMA_ID(N'catalog') IS NULL EXEC (N'CREATE SCHEMA [catalog]');
                IF SCHEMA_ID(N'HangFire') IS NULL EXEC (N'CREATE SCHEMA [HangFire]');
                """, cancellationToken);

            await EnsureAppUserAsync(connection, cancellationToken);
        }

        LogDatabaseReady(logger, databaseName);
    }

    /// <summary>Instala o actualiza las tablas de Hangfire en su schema.</summary>
    public async Task InstallHangfireAsync(CancellationToken cancellationToken)
    {
        await using var connection = new SqlConnection(options.Value.Admin);
        await connection.OpenAsync(cancellationToken);
        SqlServerObjectsInstaller.Install(connection, HangfireSchema, enableHeavyMigrations: true);
    }

    /// <summary>
    /// Crea (o sincroniza) el usuario contenido de la aplicación con las credenciales de
    /// <c>ConnectionStrings:Catalog</c>: DML en catalog y HangFire, y nada sobre los schemas de tenants.
    /// </summary>
    private async Task EnsureAppUserAsync(SqlConnection connection, CancellationToken cancellationToken)
    {
        var app = new SqlConnectionStringBuilder(options.Value.Catalog);
        if (!SafeIdentifier().IsMatch(app.UserID) || string.IsNullOrEmpty(app.Password))
        {
            throw new InvalidOperationException("ConnectionStrings:Catalog debe usar un usuario SQL válido (letras, números y guion bajo) con contraseña.");
        }

        await ExecuteAsync(connection, """
            DECLARE @sql nvarchar(max) =
                CASE WHEN EXISTS (SELECT 1 FROM sys.database_principals WHERE name = @user) THEN N'ALTER' ELSE N'CREATE' END
                + N' USER ' + QUOTENAME(@user) + N' WITH PASSWORD = ' + QUOTENAME(@password, N'''') + N', DEFAULT_SCHEMA = [catalog];'
                + N' GRANT SELECT, INSERT, UPDATE, DELETE ON SCHEMA::[catalog] TO ' + QUOTENAME(@user) + N';'
                + N' GRANT SELECT, INSERT, UPDATE, DELETE, EXECUTE ON SCHEMA::[HangFire] TO ' + QUOTENAME(@user) + N';';
            EXEC (@sql);
            """, cancellationToken, ("@user", app.UserID), ("@password", app.Password));
    }

    internal static async Task ExecuteAsync(
        SqlConnection connection,
        string sql,
        CancellationToken cancellationToken,
        params (string Name, string Value)[] parameters)
    {
#pragma warning disable CA2100 // El SQL es constante; los valores van como parámetros y los identificadores con QUOTENAME.
        await using var command = new SqlCommand(sql, connection);
#pragma warning restore CA2100
        foreach (var (name, value) in parameters)
        {
            command.Parameters.Add(new SqlParameter(name, System.Data.SqlDbType.NVarChar, 128) { Value = value });
        }

        await command.ExecuteNonQueryAsync(cancellationToken);
    }

    [LoggerMessage(Level = LogLevel.Information, Message = "Base de datos {Database} lista (contenida, schemas y usuario de la aplicación)")]
    private static partial void LogDatabaseReady(ILogger logger, string database);
}
