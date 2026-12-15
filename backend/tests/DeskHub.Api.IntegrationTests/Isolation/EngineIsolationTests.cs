using DeskHub.Api.IntegrationTests.Infrastructure;
using DeskHub.Api.IntegrationTests.Platform;
using DeskHub.Application.Abstractions;
using DeskHub.Domain.Catalog;
using DeskHub.Domain.Sla;
using DeskHub.Domain.Tickets;
using DeskHub.Infrastructure.MultiTenancy;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace DeskHub.Api.IntegrationTests.Isolation;

/// <summary>
/// Aislamiento garantizado por SQL Server, no por el código: aunque la aplicación escribiera
/// una consulta equivocada, el usuario de un tenant no puede leer nada fuera de su schema.
/// </summary>
public sealed class EngineIsolationTests(DeskHubFixture fixture)
{
    private const int PermissionDenied = 229;

    [Fact]
    public async Task UsuarioDeUnTenant_NoPuedeLeerElSchemaDeOtro()
    {
        var acme = await fixture.CreateTenantAsync();
        var andina = await fixture.CreateTenantAsync();
        await using var acmeConnection = await fixture.OpenTenantConnectionAsync(acme.Slug);

        var act = () => ProvisioningTests.QuerySingleAsync(acmeConnection,
            $"SELECT COUNT(*) FROM [{TenantSlug.ToSchemaName(andina.Slug)}].[Users]");

        (await act.Should().ThrowAsync<SqlException>()).Which.Number.Should().Be(PermissionDenied);
    }

    [Fact]
    public async Task UsuarioDeUnTenant_NoPuedeLeerElCatalogo()
    {
        var acme = await fixture.CreateTenantAsync();
        await using var connection = await fixture.OpenTenantConnectionAsync(acme.Slug);

        var act = () => ProvisioningTests.QuerySingleAsync(connection, "SELECT COUNT(*) FROM [catalog].[Tenants]");

        (await act.Should().ThrowAsync<SqlException>()).Which.Number.Should().Be(PermissionDenied);
    }

    [Fact]
    public async Task UsuarioDeUnTenant_NoPuedeCrearObjetosFueraDeSuSchema()
    {
        var acme = await fixture.CreateTenantAsync();
        var andina = await fixture.CreateTenantAsync();
        await using var connection = await fixture.OpenTenantConnectionAsync(acme.Slug);

        var inDbo = () => ProvisioningTests.QuerySingleAsync(connection, "CREATE TABLE [dbo].[Intruso] (Id int)");
        var inOther = () => ProvisioningTests.QuerySingleAsync(connection,
            $"CREATE TABLE [{TenantSlug.ToSchemaName(andina.Slug)}].[Intruso] (Id int)");

        await inDbo.Should().ThrowAsync<SqlException>();
        await inOther.Should().ThrowAsync<SqlException>();
    }

    [Fact]
    public async Task UsuarioDeLaAplicacion_NoPuedeLeerLosSchemasDeTenants()
    {
        var acme = await fixture.CreateTenantAsync();
        await using var connection = await DeskHubFixture.OpenConnectionAsync(fixture.CatalogConnectionString);

        var act = () => ProvisioningTests.QuerySingleAsync(connection,
            $"SELECT COUNT(*) FROM [{TenantSlug.ToSchemaName(acme.Slug)}].[Users]");

        (await act.Should().ThrowAsync<SqlException>()).Which.Number.Should().Be(PermissionDenied);
    }

    [Fact]
    public async Task ConsultaSinSchema_ResuelveAlSchemaDelTenantConectado()
    {
        var acme = await fixture.CreateTenantAsync();
        var andina = await fixture.CreateTenantAsync();

        await using var acmeConnection = await fixture.OpenTenantConnectionAsync(acme.Slug);
        await using var andinaConnection = await fixture.OpenTenantConnectionAsync(andina.Slug);

        // La misma consulta, sin schema, devuelve el owner de cada tenant.
        (await ProvisioningTests.QuerySingleAsync(acmeConnection, "SELECT Email FROM [Users]")).Should().Be(acme.OwnerEmail);
        (await ProvisioningTests.QuerySingleAsync(andinaConnection, "SELECT Email FROM [Users]")).Should().Be(andina.OwnerEmail);
    }

    [Fact]
    public async Task NumeracionDeTickets_EmpiezaEnUnoEnCadaTenant()
    {
        var acme = await fixture.CreateTenantAsync();
        var andina = await fixture.CreateTenantAsync();

        var acmeNumbers = await CreateTicketsAsync(acme.Slug, count: 2);
        var andinaNumbers = await CreateTicketsAsync(andina.Slug, count: 1);

        acmeNumbers.Should().Equal(1, 2);
        andinaNumbers.Should().Equal(1);
    }

    private async Task<long[]> CreateTicketsAsync(string slug, int count)
    {
        await using var scope = fixture.Factory.Services.CreateAsyncScope();
        var tenant = await scope.ServiceProvider.GetRequiredService<ITenantStore>().FindBySlugAsync(slug);
        await using var db = scope.ServiceProvider.GetRequiredService<TenantConnectionFactory>().CreateDbContext(tenant!);

        var requester = await db.Users.FirstAsync();
        var policy = await db.SlaPolicies.FirstAsync();
        var tickets = Enumerable.Range(1, count)
            .Select(i => Ticket.Create($"Ticket {i}", "Descripción", requester.Id, teamId: null, policy, actorId: null, DateTimeOffset.UtcNow))
            .ToList();

        foreach (var ticket in tickets)
        {
            db.Tickets.Add(ticket);
            await db.SaveChangesAsync();
        }

        return [.. tickets.Select(t => t.Number)];
    }
}
