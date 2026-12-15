using DeskHub.Application.Abstractions;
using Microsoft.Extensions.DependencyInjection;

namespace DeskHub.Infrastructure.MultiTenancy;

/// <summary>
/// Crea un scope de DI ya ligado a un tenant: su <c>TenantDbContext</c> (con el interceptor de eventos)
/// usa la conexión de ese tenant. Lo usan el despacho post-commit y, desde el Sprint 4, los jobs.
/// </summary>
public sealed class TenantScopeFactory(IServiceScopeFactory scopes)
{
    public AsyncServiceScope CreateScope(TenantInfo tenant)
    {
        ArgumentNullException.ThrowIfNull(tenant);

        var scope = scopes.CreateAsyncScope();
        scope.ServiceProvider.GetRequiredService<ITenantContextSetter>().SetTenant(tenant);
        return scope;
    }
}
