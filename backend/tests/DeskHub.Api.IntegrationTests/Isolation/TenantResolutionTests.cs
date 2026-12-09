using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using DeskHub.Api.IntegrationTests.Infrastructure;

namespace DeskHub.Api.IntegrationTests.Isolation;

/// <summary>Aislamiento en la API: resolución del tenant y tokens cruzados.</summary>
public sealed class TenantResolutionTests(DeskHubFixture fixture)
{
    [Fact]
    public async Task TokenDeOtroTenant_Responde403()
    {
        var acme = await fixture.CreateTenantAsync();
        var andina = await fixture.CreateTenantAsync();
        using var acmeClient = await fixture.LoginAsync(acme);

        // Mismo token de acme, pero el request va al subdominio de andina.
        using var crossClient = fixture.ClientFor(andina.Slug);
        crossClient.DefaultRequestHeaders.Authorization = acmeClient.DefaultRequestHeaders.Authorization;

        var response = await crossClient.GetAsync("/api/me");

        response.StatusCode.Should().Be(HttpStatusCode.Forbidden);
        (await Detail(response)).Should().Be("El token no pertenece a este tenant.");
    }

    [Fact]
    public async Task TokenDeOtroTenant_PorHeader_Responde403()
    {
        var acme = await fixture.CreateTenantAsync();
        var andina = await fixture.CreateTenantAsync();
        using var acmeClient = await fixture.LoginAsync(acme);

        using var request = new HttpRequestMessage(HttpMethod.Get, "/api/me");
        request.Headers.Authorization = acmeClient.DefaultRequestHeaders.Authorization;
        request.Headers.Add("X-Tenant", andina.Slug);
        using var platform = fixture.PlatformClient();

        (await platform.SendAsync(request)).StatusCode.Should().Be(HttpStatusCode.Forbidden);
    }

    [Fact]
    public async Task SubdominioYHeaderDistintos_Responde400()
    {
        var acme = await fixture.CreateTenantAsync();
        using var client = fixture.ClientFor(acme.Slug);
        client.DefaultRequestHeaders.Add("X-Tenant", "otro-tenant");

        var response = await client.PostAsJsonAsync("/api/auth/login", new { email = acme.OwnerEmail, password = acme.OwnerPassword });

        response.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await Detail(response)).Should().Contain("distintos");
    }

    [Fact]
    public async Task TenantInexistente_Responde404()
    {
        using var client = fixture.ClientFor(DeskHubFixture.UniqueSlug("nadie"));

        var response = await client.PostAsJsonAsync("/api/auth/login", new { email = "a@b.test", password = "x" });

        response.StatusCode.Should().Be(HttpStatusCode.NotFound);
    }

    [Fact]
    public async Task SinTenant_Responde400()
    {
        using var client = fixture.PlatformClient();

        var response = await client.GetAsync("/api/me");

        response.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await Detail(response)).Should().Contain("X-Tenant");
    }

    [Fact]
    public async Task Owner_NoPuedeEntrarAOtroTenantConSusCredenciales()
    {
        var acme = await fixture.CreateTenantAsync();
        var andina = await fixture.CreateTenantAsync();
        using var client = fixture.ClientFor(andina.Slug);

        var response = await client.PostAsJsonAsync("/api/auth/login", new { email = acme.OwnerEmail, password = acme.OwnerPassword });

        response.StatusCode.Should().Be(HttpStatusCode.Unauthorized);
    }

    private static async Task<string?> Detail(HttpResponseMessage response) =>
        (await response.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("detail").GetString();
}
