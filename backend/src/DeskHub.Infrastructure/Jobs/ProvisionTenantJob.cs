using DeskHub.Application.Abstractions;
using DeskHub.Infrastructure.MultiTenancy;
using Hangfire;
using Hangfire.Server;

namespace DeskHub.Infrastructure.Jobs;

/// <summary>
/// Job de Hangfire que aprovisiona un tenant. Los argumentos solo llevan el Id:
/// la contraseña del owner ya está hasheada en el catálogo y nunca viaja en el job.
/// </summary>
public sealed class ProvisionTenantJob(TenantProvisioner provisioner)
{
    public const string Queue = "provisioning";
    public const int MaxRetries = 3;

    [Queue(Queue)]
    [AutomaticRetry(Attempts = MaxRetries, DelaysInSeconds = [10, 30, 60])]
    public async Task RunAsync(Guid tenantId, PerformContext? context, CancellationToken cancellationToken)
    {
        try
        {
            await provisioner.ProvisionAsync(tenantId, cancellationToken);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            // Sin contexto (ejecución directa) no hay reintentos: el intento es el último.
            var retryCount = context?.GetJobParameter<int>("RetryCount") ?? MaxRetries;
            await provisioner.RecordFailureAsync(tenantId, ex, isFinalAttempt: retryCount >= MaxRetries, CancellationToken.None);
            throw;
        }
    }
}

/// <summary>Encola el aprovisionamiento en Hangfire.</summary>
public sealed class HangfireProvisioningScheduler(IBackgroundJobClient jobs) : ITenantProvisioningScheduler
{
    public Task EnqueueAsync(Guid tenantId, CancellationToken cancellationToken = default)
    {
        jobs.Enqueue<ProvisionTenantJob>(job => job.RunAsync(tenantId, null, CancellationToken.None));
        return Task.CompletedTask;
    }
}
