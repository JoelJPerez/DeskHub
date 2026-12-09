using DeskHub.Infrastructure.MultiTenancy;

namespace DeskHub.Api.Hosting;

/// <summary>
/// Aplica las migraciones al arrancar (solo con Database:MigrateOnStartup, en desarrollo y tests).
/// Se registra antes que el servidor de Hangfire, así que termina antes de que corra cualquier job.
/// En producción las migraciones son un paso de despliegue: <c>dotnet DeskHub.Api.dll migrate</c>.
/// </summary>
public sealed class DatabaseMigrationHostedService(IServiceScopeFactory scopes) : IHostedService
{
    public async Task StartAsync(CancellationToken cancellationToken)
    {
        await using var scope = scopes.CreateAsyncScope();
        await scope.ServiceProvider.GetRequiredService<TenantMigrator>().MigrateAllAsync(cancellationToken);
    }

    public Task StopAsync(CancellationToken cancellationToken) => Task.CompletedTask;
}

/// <summary>Comandos de línea de comandos de la API.</summary>
public static class CliCommands
{
    /// <summary>Ejecuta <c>migrate</c> y devuelve el código de salida (distinto de 0 si algún tenant falló).</summary>
    public static async Task<int> MigrateAsync(IServiceProvider services)
    {
        ArgumentNullException.ThrowIfNull(services);

        await using var scope = services.CreateAsyncScope();
        var report = await scope.ServiceProvider.GetRequiredService<TenantMigrator>().MigrateAllAsync(CancellationToken.None);
        return report.FailedTenants.Count == 0 ? 0 : 1;
    }
}
