using DeskHub.Infrastructure.Persistence.Catalog;
using DeskHub.Infrastructure.Persistence.Tenants;
using Microsoft.EntityFrameworkCore;

namespace DeskHub.Api.IntegrationTests.Persistence;

/// <summary>Falla si alguien cambia el modelo sin generar la migración correspondiente.</summary>
public sealed class ModelTests
{
    [Fact]
    public void Catalogo_NoTieneCambiosSinMigrar()
    {
        using var db = new CatalogDbContext(new DbContextOptionsBuilder<CatalogDbContext>()
            .UseSqlServer("Server=.;Database=DeskHub", CatalogDbContext.ConfigureSqlServer).Options);

        db.Database.HasPendingModelChanges().Should().BeFalse();
    }

    [Fact]
    public void ModeloDeTenant_NoTieneCambiosSinMigrar()
    {
        using var db = new TenantDbContext(new DbContextOptionsBuilder<TenantDbContext>()
            .UseSqlServer("Server=.;Database=DeskHub").Options);

        db.Database.HasPendingModelChanges().Should().BeFalse();
    }

    [Fact]
    public void ModeloDeTenant_NoDeclaraSchemas()
    {
        using var db = new TenantDbContext(new DbContextOptionsBuilder<TenantDbContext>()
            .UseSqlServer("Server=.;Database=DeskHub").Options);

        db.Model.GetEntityTypes().Select(e => e.GetSchema()).Should().AllSatisfy(s => s.Should().BeNull());
        db.Model.GetSequences().Should().ContainSingle().Which.Schema.Should().BeNull();
        TenantDbContext.LatestMigration.Should().NotBeNull();
    }
}
