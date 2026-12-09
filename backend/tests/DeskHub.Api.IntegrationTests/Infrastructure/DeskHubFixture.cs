using System.Net.Http.Json;
using DeskHub.Api.Endpoints;
using DeskHub.Application.Features.Platform;
using DeskHub.Infrastructure.MultiTenancy;
using Microsoft.Data.SqlClient;
using Microsoft.Extensions.DependencyInjection;
using Testcontainers.MsSql;

[assembly: AssemblyFixture(typeof(DeskHub.Api.IntegrationTests.Infrastructure.DeskHubFixture))]

namespace DeskHub.Api.IntegrationTests.Infrastructure;

public sealed record TestTenant(string Slug, string OwnerEmail, string OwnerPassword);

/// <summary>
/// Un contenedor de SQL Server 2025 y una instancia de la API para todo el ensamblado de tests.
/// Cada test crea sus propios tenants con slugs únicos, así que no hace falta limpiar entre tests.
/// </summary>
public sealed class DeskHubFixture : IAsyncLifetime
{
    public const string Image = "mcr.microsoft.com/mssql/server:2025-CU11-ubuntu-24.04";

    // Solo letras y números: con símbolos el contenedor de SQL Server 2025 se cayó en Docker Desktop (WSL2).
    private const string SaPassword = "DeskHubTests2026Sa";

    private readonly MsSqlContainer _sql = new MsSqlBuilder(Image).WithPassword(SaPassword).Build();

    public DeskHubApiFactory Factory { get; private set; } = null!;

    public string AdminConnectionString { get; private set; } = null!;

    public string CatalogConnectionString { get; private set; } = null!;

    public async ValueTask InitializeAsync()
    {
        await _sql.StartAsync();

        var server = new SqlConnectionStringBuilder(_sql.GetConnectionString())
        {
            InitialCatalog = "DeskHub",
            TrustServerCertificate = true,
            Encrypt = true,
        };

        AdminConnectionString = server.ConnectionString;
        CatalogConnectionString = new SqlConnectionStringBuilder(server.ConnectionString)
        {
            UserID = "deskhub_app",
            Password = "DeskHubAppTests2026",
        }.ConnectionString;

        var template = new SqlConnectionStringBuilder(server.ConnectionString);
        template.Remove("User ID");
        template.Remove("Password");

        Factory = new DeskHubApiFactory(AdminConnectionString, CatalogConnectionString, template.ConnectionString);

        // Arranca el host: aplica el bootstrap y las migraciones antes del primer test.
        _ = Factory.Server;
    }

    public async ValueTask DisposeAsync()
    {
        if (Factory is not null)
        {
            await Factory.DisposeAsync();
        }

        await _sql.DisposeAsync();
    }

    /// <summary>Cliente que resuelve el tenant por subdominio (<c>{slug}.localhost</c>) y guarda cookies.</summary>
    public HttpClient ClientFor(string slug) =>
        Factory.CreateClient(new() { BaseAddress = new Uri($"http://{slug}.localhost"), HandleCookies = true });

    /// <summary>Cliente sin tenant en el Host (para endpoints de plataforma o el header X-Tenant).</summary>
    public HttpClient PlatformClient() =>
        Factory.CreateClient(new() { BaseAddress = new Uri("http://localhost"), HandleCookies = true });

    public static string UniqueSlug(string prefix = "t") => $"{prefix}{Guid.NewGuid():N}"[..20];

    /// <summary>Registra un tenant y espera a que quede activo (el aprovisionamiento corre en línea en los tests).</summary>
    public async Task<TestTenant> CreateTenantAsync(string? slug = null, string plan = "pro", string? ownerEmail = null)
    {
        slug ??= UniqueSlug();
        var tenant = new TestTenant(slug, ownerEmail ?? $"owner@{slug}.test", "Owner12345");

        using var client = PlatformClient();
        var response = await client.PostAsJsonAsync("/api/platform/tenants", new RegisterTenantCommand(
            $"Empresa {slug}", slug, "Owner de Prueba", tenant.OwnerEmail, tenant.OwnerPassword, plan));
        response.EnsureSuccessStatusCode();

        var status = await client.GetFromJsonAsync<TenantStatusDto>($"/api/platform/tenants/{slug}/status");
        status!.Status.Should().Be("Active", "el aprovisionamiento en línea debió terminar");
        return tenant;
    }

    /// <summary>Inicia sesión como el owner y devuelve un cliente con el access token.</summary>
    public async Task<HttpClient> LoginAsync(TestTenant tenant)
    {
        var client = ClientFor(tenant.Slug);
        var response = await client.PostAsJsonAsync("/api/auth/login", new LoginRequest(tenant.OwnerEmail, tenant.OwnerPassword));
        response.EnsureSuccessStatusCode();

        var session = await response.Content.ReadFromJsonAsync<SessionResponse>();
        client.DefaultRequestHeaders.Authorization = new("Bearer", session!.AccessToken);
        return client;
    }

    /// <summary>Conexión directa con el usuario de base de datos de un tenant (para probar el aislamiento en el motor).</summary>
    public async Task<SqlConnection> OpenTenantConnectionAsync(string slug)
    {
        await using var scope = Factory.Services.CreateAsyncScope();
        var tenant = await scope.ServiceProvider.GetRequiredService<DeskHub.Application.Abstractions.ITenantStore>().FindBySlugAsync(slug);
        var connectionString = scope.ServiceProvider.GetRequiredService<TenantConnectionFactory>().CreateConnectionString(tenant!);

        var connection = new SqlConnection(connectionString);
        await connection.OpenAsync();
        return connection;
    }

    public static async Task<SqlConnection> OpenConnectionAsync(string connectionString)
    {
        var connection = new SqlConnection(connectionString);
        await connection.OpenAsync();
        return connection;
    }
}
