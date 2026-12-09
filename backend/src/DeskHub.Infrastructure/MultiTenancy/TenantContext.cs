using DeskHub.Application.Abstractions;

namespace DeskHub.Infrastructure.MultiTenancy;

/// <summary>Fija el tenant del scope. Solo la infraestructura (middleware, filtro del hub, jobs) lo usa.</summary>
public interface ITenantContextSetter
{
    void SetTenant(TenantInfo tenant);
}

/// <summary>Tenant del scope actual (scoped).</summary>
public sealed class TenantContext : ITenantContext, ITenantContextSetter
{
    private TenantInfo? _tenant;

    public bool IsResolved => _tenant is not null;

    public TenantInfo Tenant =>
        _tenant ?? throw new InvalidOperationException("El scope actual no tiene un tenant resuelto.");

    public void SetTenant(TenantInfo tenant)
    {
        ArgumentNullException.ThrowIfNull(tenant);

        // Un scope pertenece a un solo tenant: cambiarlo a mitad de camino sería una fuga.
        if (_tenant is not null && _tenant.Id != tenant.Id)
        {
            throw new InvalidOperationException("El scope ya pertenece a otro tenant.");
        }

        _tenant = tenant;
    }
}
