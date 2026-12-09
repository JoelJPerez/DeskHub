using DeskHub.Application.Abstractions;
using DeskHub.Application.Common;
using DeskHub.Domain.Catalog;
using Mediator;
using Microsoft.EntityFrameworkCore;

namespace DeskHub.Application.Features.Platform;

public sealed record TenantStatusDto(string Slug, string Name, string Status, string? Message)
{
    public static TenantStatusDto From(Tenant tenant)
    {
        ArgumentNullException.ThrowIfNull(tenant);
        return new(tenant.Slug, tenant.Name, tenant.Status.ToString(), MessageFor(tenant.Status));
    }

    // El detalle técnico del error queda en el catálogo y en los logs; al público solo se le da un mensaje.
    private static string? MessageFor(TenantStatus status) => status switch
    {
        TenantStatus.Provisioning => "Estamos preparando tu helpdesk.",
        TenantStatus.Active => null,
        TenantStatus.Suspended => "El helpdesk está suspendido.",
        TenantStatus.Failed => "No pudimos preparar tu helpdesk. Ya estamos revisando el problema.",
        _ => null,
    };
}

/// <summary>Estado del aprovisionamiento; el frontend lo consulta mientras espera.</summary>
public sealed record GetTenantStatusQuery(string Slug) : IQuery<TenantStatusDto>;

public sealed class GetTenantStatusHandler(ICatalogDbContext catalog) : IQueryHandler<GetTenantStatusQuery, TenantStatusDto>
{
    public async ValueTask<TenantStatusDto> Handle(GetTenantStatusQuery query, CancellationToken cancellationToken)
    {
        var slug = TenantSlug.Normalize(query.Slug);
        var tenant = await catalog.Tenants.AsNoTracking().FirstOrDefaultAsync(t => t.Slug == slug, cancellationToken)
            ?? throw new NotFoundException($"No existe un helpdesk con el identificador '{slug}'.");

        return TenantStatusDto.From(tenant);
    }
}

public sealed record SlugAvailabilityDto(string Slug, bool Available, string? Reason);

/// <summary>Disponibilidad de un identificador, para validar el formulario mientras se escribe.</summary>
public sealed record CheckSlugAvailabilityQuery(string Slug) : IQuery<SlugAvailabilityDto>;

public sealed class CheckSlugAvailabilityHandler(ICatalogDbContext catalog) : IQueryHandler<CheckSlugAvailabilityQuery, SlugAvailabilityDto>
{
    public async ValueTask<SlugAvailabilityDto> Handle(CheckSlugAvailabilityQuery query, CancellationToken cancellationToken)
    {
        var slug = TenantSlug.Normalize(query.Slug);

        if (TenantSlug.Validate(slug) is { } error)
        {
            return new(slug, false, error);
        }

        var taken = await catalog.Tenants.AnyAsync(t => t.Slug == slug, cancellationToken);
        return new(slug, !taken, taken ? "El identificador ya está en uso." : null);
    }
}
