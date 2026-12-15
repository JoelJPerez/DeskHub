using System.Net.Http.Json;
using DeskHub.Api.Endpoints;
using DeskHub.Application.Features.Platform;
using DeskHub.Infrastructure.MultiTenancy;
using DeskHub.Infrastructure.Persistence.Interceptors;
using Mediator;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Data.SqlClient;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Logging;
using Testcontainers.MsSql;

[assembly: AssemblyFixture(typeof(DeskHub.Api.IntegrationTests.Infrastructure.DeskHubFixture))]

namespace DeskHub.Api.IntegrationTests.Infrastructure;

public sealed record TestTenant(string Slug, string OwnerEmail, string OwnerPassword);

public sealed record TestUser(Guid Id, string Email, string Password, string Role)
{
    public const string DefaultPassword = "Usuario12345";
}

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

    /// <summary>Publicador de prueba de <see cref="RecordingApi"/>.</summary>
    public RecordingPublisher Publisher { get; } = new();

    /// <summary>Logs de Warning o superior del interceptor de eventos en <see cref="RecordingApi"/>.</summary>
    public CapturingLoggerProvider Logs { get; } = new();

    /// <summary>
    /// La misma API, pero con <see cref="Publisher"/> en lugar de Mediator para los eventos post-commit.
    /// No migra al arrancar: el host principal ya lo hizo y no deben competir.
    /// </summary>
    public WebApplicationFactory<Program> RecordingApi { get; private set; } = null!;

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

        RecordingApi = Factory.WithWebHostBuilder(builder =>
        {
            builder.UseSetting("Database:MigrateOnStartup", "false");
            builder.ConfigureTestServices(services =>
            {
                services.RemoveAll<IPublisher>();
                services.AddSingleton<IPublisher>(Publisher);
                // Serilog reemplaza a los providers: el logger del interceptor se toma directo del de prueba.
                services.AddSingleton(new LoggerFactory([Logs]).CreateLogger<DomainEventInterceptor>());
            });
        });
    }

    public async ValueTask DisposeAsync()
    {
        if (Factory is not null)
        {
            await RecordingApi.DisposeAsync();
            await Factory.DisposeAsync();
            if (Directory.Exists(Factory.AttachmentsPath))
            {
                Directory.Delete(Factory.AttachmentsPath, recursive: true);
            }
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

    private readonly System.Collections.Concurrent.ConcurrentDictionary<string, Lazy<Task<object>>> _shared = new();

    /// <summary>
    /// Escenario compartido por clave y creado una sola vez por corrida (por ejemplo, para todas las filas de
    /// una Theory). xUnit no garantiza que un fixture de clase pueda depender de este, por eso se cachea aquí.
    /// </summary>
    public async Task<T> SharedScenarioAsync<T>(string key, Func<Task<T>> create)
        where T : class
    {
        ArgumentNullException.ThrowIfNull(create);
        var lazy = _shared.GetOrAdd(key, _ => new Lazy<Task<object>>(async () => await create()));
        return (T)await lazy.Value;
    }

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

    /// <summary>Inicia sesión con cualquier usuario del tenant.</summary>
    public async Task<HttpClient> LoginAsync(string slug, string email, string password)
    {
        var client = ClientFor(slug);
        var response = await client.PostAsJsonAsync("/api/auth/login", new LoginRequest(email, password));
        response.EnsureSuccessStatusCode();

        var session = await response.Content.ReadFromJsonAsync<SessionResponse>();
        client.DefaultRequestHeaders.Authorization = new("Bearer", session!.AccessToken);
        return client;
    }

    /// <summary>Crea un usuario con el Owner del tenant y devuelve sus credenciales.</summary>
    public async Task<TestUser> CreateUserAsync(TestTenant tenant, string role, string? name = null)
    {
        using var owner = await LoginAsync(tenant);
        var email = $"{role.ToLowerInvariant()}-{Guid.NewGuid():N}"[..20] + $"@{tenant.Slug}.test";
        var response = await owner.PostAsJsonAsync("/api/users", new
        {
            email,
            fullName = name ?? $"{role} de prueba",
            role,
            password = TestUser.DefaultPassword,
        });
        response.EnsureSuccessStatusCode();

        var user = await response.Content.ReadFromJsonAsync<DeskHub.Application.Features.Users.UserDto>();
        return new TestUser(user!.Id, email, TestUser.DefaultPassword, role);
    }

    /// <summary>Cliente con la sesión del usuario indicado.</summary>
    public Task<HttpClient> LoginAsync(TestTenant tenant, TestUser user) => LoginAsync(tenant.Slug, user.Email, user.Password);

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

    /// <summary>Scope de DI ligado al tenant (como un request): su TenantDbContext lleva el interceptor de eventos.</summary>
    public static async Task<AsyncServiceScope> TenantScopeAsync(IServiceProvider services, string slug)
    {
        var tenant = await services.GetRequiredService<DeskHub.Application.Abstractions.ITenantStore>().FindBySlugAsync(slug);
        return services.GetRequiredService<TenantScopeFactory>().CreateScope(tenant!);
    }

    /// <summary>Ejecuta SQL con la identidad admin (por ejemplo, un trigger de prueba en el schema de un tenant).</summary>
    public async Task ExecuteAdminAsync(string sql)
    {
        await using var connection = await OpenConnectionAsync(AdminConnectionString);
        await using var command = connection.CreateCommand();
#pragma warning disable CA2100 // SQL de prueba armado con nombres de schema controlados por el test.
        command.CommandText = sql;
#pragma warning restore CA2100
        await command.ExecuteNonQueryAsync();
    }

    public static async Task<SqlConnection> OpenConnectionAsync(string connectionString)
    {
        var connection = new SqlConnection(connectionString);
        await connection.OpenAsync();
        return connection;
    }
}
