using DeskHub.Infrastructure.Persistence.Catalog;
using DeskHub.Infrastructure.Persistence.Tenants;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;

namespace DeskHub.Infrastructure.Persistence;

// Fábricas para `dotnet ef migrations add`: generar migraciones no se conecta a la base de datos.
// Las migraciones se aplican con el comando `migrate` de la API, nunca con `dotnet ef database update`.

internal sealed class CatalogDesignTimeFactory : IDesignTimeDbContextFactory<CatalogDbContext>
{
    public CatalogDbContext CreateDbContext(string[] args) =>
        new(new DbContextOptionsBuilder<CatalogDbContext>()
            .UseSqlServer("Server=localhost,14330;Database=DeskHub;Integrated Security=false", CatalogDbContext.ConfigureSqlServer)
            .Options);
}

internal sealed class TenantDesignTimeFactory : IDesignTimeDbContextFactory<TenantDbContext>
{
    public TenantDbContext CreateDbContext(string[] args) =>
        new(new DbContextOptionsBuilder<TenantDbContext>()
            .UseSqlServer("Server=localhost,14330;Database=DeskHub;Integrated Security=false")
            .Options);
}
