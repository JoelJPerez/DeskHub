using DeskHub.Application.Abstractions;
using DeskHub.Infrastructure.Jobs;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace DeskHub.Api.IntegrationTests.Infrastructure;

/// <summary>La API real contra el SQL Server del contenedor, sin servidor de Hangfire.</summary>
public sealed class DeskHubApiFactory(string adminConnection, string catalogConnection, string tenantTemplate)
    : WebApplicationFactory<Program>
{
    /// <summary>Carpeta temporal de adjuntos de esta corrida; el fixture la borra al terminar.</summary>
    public string AttachmentsPath { get; } = Path.Combine(Path.GetTempPath(), $"deskhub-tests-{Guid.NewGuid():N}");

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseEnvironment("Testing");

        // UseSetting se aplica antes de que Program lea la configuración.
        builder.UseSetting("ConnectionStrings:Admin", adminConnection);
        builder.UseSetting("ConnectionStrings:Catalog", catalogConnection);
        builder.UseSetting("ConnectionStrings:TenantTemplate", tenantTemplate);
        builder.UseSetting("Database:MigrateOnStartup", "true");
        builder.UseSetting("Tenancy:CredentialSecrets:1", "secreto-de-tests-para-credenciales-de-tenant-01");
        builder.UseSetting("Jwt:SigningKey", "clave-de-tests-para-firmar-jwt-0123456789abcdef");
        builder.UseSetting("Hangfire:Enabled", "false");
        builder.UseSetting("Storage:AttachmentsPath", AttachmentsPath);
        builder.UseSetting("RateLimiting:LoginPerMinute", "10000");
        builder.UseSetting("RateLimiting:RegisterPerHour", "10000");
        builder.UseSetting("Serilog:MinimumLevel:Default", "Warning");

        builder.ConfigureTestServices(services =>
        {
            services.RemoveAll<ITenantProvisioningScheduler>();
            services.AddScoped<ITenantProvisioningScheduler, InlineProvisioningScheduler>();
        });
    }
}

/// <summary>Ejecuta el job de aprovisionamiento en línea, en su propio scope, como lo haría Hangfire.</summary>
public sealed class InlineProvisioningScheduler(IServiceScopeFactory scopes) : ITenantProvisioningScheduler
{
    public async Task EnqueueAsync(Guid tenantId, CancellationToken cancellationToken = default)
    {
        await using var scope = scopes.CreateAsyncScope();
        var job = scope.ServiceProvider.GetRequiredService<ProvisionTenantJob>();
        try
        {
            await job.RunAsync(tenantId, context: null, CancellationToken.None);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            // El job ya marcó el tenant como fallido; el test lo verá en el endpoint de estado.
        }
    }
}
