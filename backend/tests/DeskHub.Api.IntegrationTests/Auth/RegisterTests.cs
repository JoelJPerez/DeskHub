using System.Net;
using System.Net.Http.Json;
using DeskHub.Api.Endpoints;
using DeskHub.Api.IntegrationTests.Infrastructure;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;

namespace DeskHub.Api.IntegrationTests.Auth;

public sealed class RegisterTests(DeskHubFixture fixture)
{
    [Fact]
    public async Task Registro_DevuelveSesionDeCliente_YLuegoPuedeIniciarSesion()
    {
        var tenant = await fixture.CreateTenantAsync();
        using var client = fixture.ClientFor(tenant.Slug);

        var response = await client.PostAsJsonAsync("/api/auth/register", Body("Ana@Cliente.test"));

        var session = await response.ShouldBeAsync<SessionResponse>(HttpStatusCode.Created);
        session.User.Role.Should().Be("Customer");
        session.User.Email.Should().Be("ana@cliente.test");
        response.Headers.GetValues("Set-Cookie").Should().Contain(c => c.StartsWith(AuthEndpoints.RefreshCookie, StringComparison.Ordinal));

        using var again = fixture.ClientFor(tenant.Slug);
        (await again.PostAsJsonAsync("/api/auth/login", new LoginRequest("ana@cliente.test", "Cliente123"))).StatusCode
            .Should().Be(HttpStatusCode.OK);
    }

    [Fact]
    public async Task Registro_ConElRegistroDesactivado_Da403()
    {
        var tenant = await fixture.CreateTenantAsync();
        using var owner = await fixture.LoginAsync(tenant);
        var settings = await owner.GetFromJsonAsync<Dictionary<string, object?>>("/api/settings");
        settings!["allowCustomerSignup"] = false;
        (await owner.PutAsJsonAsync("/api/settings", settings)).EnsureSuccessStatusCode();

        using var client = fixture.ClientFor(tenant.Slug);
        var problem = await (await client.PostAsJsonAsync("/api/auth/register", Body("x@cliente.test")))
            .ShouldBeProblemAsync(HttpStatusCode.Forbidden);

        problem.GetProperty("detail").GetString().Should().Contain("no admite el registro de clientes");
    }

    [Fact]
    public async Task Registro_ConCorreoExistente_Da409()
    {
        var tenant = await fixture.CreateTenantAsync();
        using var client = fixture.ClientFor(tenant.Slug);

        await (await client.PostAsJsonAsync("/api/auth/register", Body(tenant.OwnerEmail.ToUpperInvariant())))
            .ShouldBeProblemAsync(HttpStatusCode.Conflict);
    }

    [Fact]
    public async Task Registro_ConContrasenaDebil_Da400EnEspanol()
    {
        var tenant = await fixture.CreateTenantAsync();
        using var client = fixture.ClientFor(tenant.Slug);

        var problem = await (await client.PostAsJsonAsync("/api/auth/register", new { fullName = "Ana", email = "a@b.test", password = "corta" }))
            .ShouldBeProblemAsync(HttpStatusCode.BadRequest);

        problem.GetProperty("errors").GetProperty("password")[0].GetString().Should().Contain("al menos 8 caracteres");
    }

    [Fact]
    public async Task Registro_TieneUnLimitePorTenantEIp()
    {
        await using var limited = fixture.Factory.WithWebHostBuilder(builder =>
        {
            builder.UseSetting("Database:MigrateOnStartup", "false");
            builder.UseSetting("RateLimiting:RegisterPerHour", "2");
        });
        var acme = await fixture.CreateTenantAsync();
        var andina = await fixture.CreateTenantAsync();
        using var acmeClient = limited.CreateClient(new() { BaseAddress = new Uri($"http://{acme.Slug}.localhost") });
        using var andinaClient = limited.CreateClient(new() { BaseAddress = new Uri($"http://{andina.Slug}.localhost") });

        for (var i = 0; i < 2; i++)
        {
            (await acmeClient.PostAsJsonAsync("/api/auth/register", Body($"c{i}@acme.test"))).StatusCode.Should().Be(HttpStatusCode.Created);
        }

        var rejected = await acmeClient.PostAsJsonAsync("/api/auth/register", Body("c3@acme.test"));
        await rejected.ShouldBeProblemAsync(HttpStatusCode.TooManyRequests);
        rejected.Headers.Contains("Retry-After").Should().BeTrue();

        (await andinaClient.PostAsJsonAsync("/api/auth/register", Body("c1@andina.test"))).StatusCode
            .Should().Be(HttpStatusCode.Created, "el cupo es por tenant");
    }

    private static object Body(string email) => new { fullName = "Ana Cliente", email, password = "Cliente123" };
}
