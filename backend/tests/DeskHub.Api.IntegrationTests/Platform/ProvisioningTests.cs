using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using DeskHub.Api.IntegrationTests.Infrastructure;
using DeskHub.Application.Features.Platform;
using DeskHub.Domain.Catalog;
using DeskHub.Infrastructure.MultiTenancy;
using DeskHub.Infrastructure.Persistence.Tenants;
using Microsoft.Data.SqlClient;
using Microsoft.Extensions.DependencyInjection;

namespace DeskHub.Api.IntegrationTests.Platform;

public sealed class ProvisioningTests(DeskHubFixture fixture)
{
    [Fact]
    public async Task Registro_Responde202ConLocationYTerminaActivo()
    {
        var slug = DeskHubFixture.UniqueSlug("reg");
        using var client = fixture.PlatformClient();

        var response = await client.PostAsJsonAsync("/api/platform/tenants",
            new RegisterTenantCommand("Acme Corp", slug.ToUpperInvariant(), "Ana", "ana@acme.test", "Acme12345", "free"));

        response.StatusCode.Should().Be(HttpStatusCode.Accepted);
        response.Headers.Location!.ToString().Should().Be($"/api/platform/tenants/{slug}/status");

        var status = await client.GetFromJsonAsync<TenantStatusDto>(response.Headers.Location);
        status!.Status.Should().Be("Active");
        status.Slug.Should().Be(slug);
    }

    [Fact]
    public async Task Aprovisionamiento_CreaUsuarioContenidoSchemaPropioYMigraciones()
    {
        var tenant = await fixture.CreateTenantAsync();
        var schema = TenantSlug.ToSchemaName(tenant.Slug);

        await using var admin = await DeskHubFixture.OpenConnectionAsync(fixture.AdminConnectionString);

        var userName = TenantSlug.ToDbUserName(tenant.Slug);
        var authentication = await QuerySingleAsync(admin,
            "SELECT authentication_type_desc FROM sys.database_principals WHERE name = @name", ("@name", userName));
        var defaultSchema = await QuerySingleAsync(admin,
            "SELECT default_schema_name FROM sys.database_principals WHERE name = @name", ("@name", userName));
        authentication.Should().Be("DATABASE", "es un usuario contenido, sin login en el servidor");
        defaultSchema.Should().Be(schema);

        var owner = await QuerySingleAsync(admin,
            "SELECT USER_NAME(principal_id) FROM sys.schemas WHERE name = @schema", ("@schema", schema));
        owner.Should().Be(TenantSlug.ToDbUserName(tenant.Slug));

        var tables = await QuerySingleAsync(admin,
            "SELECT COUNT(*) FROM sys.tables WHERE schema_id = SCHEMA_ID(@schema)", ("@schema", schema));
        tables.Should().Be("13", "las 12 tablas del modelo más el historial de migraciones");

        var migration = await QuerySingleAsync(admin, $"SELECT MAX(MigrationId) FROM [{schema}].[__EFMigrationsHistory]");
        migration.Should().Be(TenantDbContext.LatestMigration);

        var dboTables = await QuerySingleAsync(admin, "SELECT COUNT(*) FROM sys.tables WHERE schema_id = SCHEMA_ID('dbo')");
        dboTables.Should().Be("0", "dbo queda vacío: nada puede caer ahí por error");
    }

    [Fact]
    public async Task Aprovisionamiento_EsIdempotente()
    {
        var tenant = await fixture.CreateTenantAsync();

        await using (var scope = fixture.Factory.Services.CreateAsyncScope())
        {
            var store = scope.ServiceProvider.GetRequiredService<DeskHub.Application.Abstractions.ITenantStore>();
            var info = await store.FindBySlugAsync(tenant.Slug);
            await scope.ServiceProvider.GetRequiredService<TenantProvisioner>().ProvisionAsync(info!.Id, CancellationToken.None);
        }

        await using var connection = await fixture.OpenTenantConnectionAsync(tenant.Slug);
        (await QuerySingleAsync(connection, "SELECT COUNT(*) FROM [__EFMigrationsHistory]")).Should().Be("1");
        (await QuerySingleAsync(connection, "SELECT COUNT(*) FROM [Users]")).Should().Be("1");
        (await QuerySingleAsync(connection, "SELECT COUNT(*) FROM [Teams]")).Should().Be("1");
        (await QuerySingleAsync(connection, "SELECT COUNT(*) FROM [SlaPolicies]")).Should().Be("1");

        // El owner sigue pudiendo entrar con su contraseña original.
        using var client = await fixture.LoginAsync(tenant);
        (await client.GetAsync("/api/me")).StatusCode.Should().Be(HttpStatusCode.OK);
    }

    [Fact]
    public async Task Registro_ConSlugEnUso_Responde409()
    {
        var tenant = await fixture.CreateTenantAsync();
        using var client = fixture.PlatformClient();

        var response = await client.PostAsJsonAsync("/api/platform/tenants",
            new RegisterTenantCommand("Otra", tenant.Slug, "Ana", "ana@otra.test", "Acme12345", "pro"));

        response.StatusCode.Should().Be(HttpStatusCode.Conflict);
        var problem = await response.Content.ReadFromJsonAsync<JsonElement>();
        problem.GetProperty("detail").GetString().Should().Be($"El identificador '{tenant.Slug}' ya está en uso.");
    }

    [Fact]
    public async Task Registro_ConDatosInvalidos_Responde400ConErroresPorCampoEnEspanol()
    {
        using var client = fixture.PlatformClient();

        var response = await client.PostAsJsonAsync("/api/platform/tenants",
            new RegisterTenantCommand("", "admin", "Ana", "no-es-correo", "corta", "gold"));

        response.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        var errors = (await response.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("errors");
        errors.GetProperty("companyName")[0].GetString().Should().Be("El nombre de la empresa es obligatorio.");
        errors.GetProperty("slug")[0].GetString().Should().Be("El identificador 'admin' está reservado.");
        errors.GetProperty("ownerEmail")[0].GetString().Should().Be("El correo no tiene un formato válido.");
        errors.GetProperty("ownerPassword").EnumerateArray().Select(e => e.GetString()).Should().Contain("La contraseña debe tener al menos 8 caracteres.");
        errors.TryGetProperty("planCode", out _).Should().BeTrue();
    }

    [Fact]
    public async Task Disponibilidad_DistingueLibreOcupadoEInvalido()
    {
        var tenant = await fixture.CreateTenantAsync();
        using var client = fixture.PlatformClient();

        var taken = await client.GetFromJsonAsync<SlugAvailabilityDto>($"/api/platform/tenants/{tenant.Slug}/availability");
        var free = await client.GetFromJsonAsync<SlugAvailabilityDto>($"/api/platform/tenants/{DeskHubFixture.UniqueSlug("free")}/availability");
        var invalid = await client.GetFromJsonAsync<SlugAvailabilityDto>("/api/platform/tenants/www/availability");

        taken!.Available.Should().BeFalse();
        free!.Available.Should().BeTrue();
        invalid!.Available.Should().BeFalse();
        invalid.Reason.Should().Contain("reservado");
    }

    [Fact]
    public async Task Planes_DevuelveLosTresPlanes()
    {
        using var client = fixture.PlatformClient();

        var plans = await client.GetFromJsonAsync<List<PlanDto>>("/api/platform/plans");

        plans!.Select(p => p.Code).Should().Equal("free", "pro", "enterprise");
    }

    [Fact]
    public async Task HealthReady_ReportaElCatalogo()
    {
        using var client = fixture.PlatformClient();

        var response = await client.GetAsync("/health/ready");

        response.StatusCode.Should().Be(HttpStatusCode.OK);
        (await response.Content.ReadAsStringAsync()).Should().Contain("\"catalog\":\"Healthy\"");
    }

    internal static async Task<string?> QuerySingleAsync(SqlConnection connection, string sql, params (string Name, string Value)[] parameters)
    {
#pragma warning disable CA2100 // SQL de los tests: constantes y parámetros.
        await using var command = new SqlCommand(sql, connection);
#pragma warning restore CA2100
        foreach (var (name, value) in parameters)
        {
            command.Parameters.AddWithValue(name, value);
        }

        return (await command.ExecuteScalarAsync())?.ToString();
    }
}
