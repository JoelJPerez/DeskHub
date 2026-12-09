using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using DeskHub.Api.Endpoints;
using DeskHub.Api.IntegrationTests.Infrastructure;
using DeskHub.Application.Features.Auth;

namespace DeskHub.Api.IntegrationTests.Auth;

public sealed class AuthTests(DeskHubFixture fixture)
{
    [Fact]
    public async Task Login_PorSubdominio_DevuelveTokenYCookieHttpOnly()
    {
        var tenant = await fixture.CreateTenantAsync();
        using var client = fixture.ClientFor(tenant.Slug);

        var response = await client.PostAsJsonAsync("/api/auth/login", new LoginRequest(tenant.OwnerEmail.ToUpperInvariant(), tenant.OwnerPassword));

        response.StatusCode.Should().Be(HttpStatusCode.OK);
        var session = await response.Content.ReadFromJsonAsync<SessionResponse>();
        session!.AccessToken.Should().NotBeNullOrEmpty();
        session.User.Role.Should().Be("Owner");

        var cookie = response.Headers.GetValues("Set-Cookie").Single(c => c.StartsWith(AuthEndpoints.RefreshCookie, StringComparison.Ordinal));
        cookie.Should().Contain("httponly").And.Contain("samesite=strict").And.Contain("path=/api/auth");
        (await response.Content.ReadAsStringAsync()).Should().NotContain("refresh", "el refresh token solo viaja en la cookie");
    }

    [Fact]
    public async Task Me_DevuelvePerfilPermisosYTenant()
    {
        var tenant = await fixture.CreateTenantAsync();
        using var client = await fixture.LoginAsync(tenant);

        var me = await client.GetFromJsonAsync<MeDto>("/api/me");

        me!.Email.Should().Be(tenant.OwnerEmail);
        me.Role.Should().Be("Owner");
        me.Permissions.Should().Contain("billing.manage");
        me.Tenant.Slug.Should().Be(tenant.Slug);
        me.Tenant.PlanCode.Should().Be("pro");
    }

    [Fact]
    public async Task Login_PorHeaderXTenant_Funciona()
    {
        var tenant = await fixture.CreateTenantAsync();
        using var client = fixture.PlatformClient();
        client.DefaultRequestHeaders.Add("X-Tenant", tenant.Slug);

        var response = await client.PostAsJsonAsync("/api/auth/login", new LoginRequest(tenant.OwnerEmail, tenant.OwnerPassword));

        response.StatusCode.Should().Be(HttpStatusCode.OK);
    }

    [Fact]
    public async Task Login_ContrasenaErrada_Responde401SinRevelarQueFallo()
    {
        var tenant = await fixture.CreateTenantAsync();
        using var client = fixture.ClientFor(tenant.Slug);

        var wrongPassword = await client.PostAsJsonAsync("/api/auth/login", new LoginRequest(tenant.OwnerEmail, "Otra12345"));
        var unknownUser = await client.PostAsJsonAsync("/api/auth/login", new LoginRequest("nadie@x.test", "Otra12345"));

        wrongPassword.StatusCode.Should().Be(HttpStatusCode.Unauthorized);
        unknownUser.StatusCode.Should().Be(HttpStatusCode.Unauthorized);
        (await Detail(wrongPassword)).Should().Be("Correo o contraseña incorrectos.");
        (await Detail(unknownUser)).Should().Be("Correo o contraseña incorrectos.");
    }

    [Fact]
    public async Task Me_SinToken_Responde401EnProblemDetails()
    {
        var tenant = await fixture.CreateTenantAsync();
        using var client = fixture.ClientFor(tenant.Slug);

        var response = await client.GetAsync("/api/me");

        response.StatusCode.Should().Be(HttpStatusCode.Unauthorized);
        response.Content.Headers.ContentType!.MediaType.Should().Be("application/problem+json");
    }

    [Fact]
    public async Task Refresh_RotaElTokenYDetectaReuso()
    {
        var tenant = await fixture.CreateTenantAsync();
        using var client = fixture.ClientFor(tenant.Slug);
        var login = await client.PostAsJsonAsync("/api/auth/login", new LoginRequest(tenant.OwnerEmail, tenant.OwnerPassword));
        var original = CookieValue(login);

        var refreshed = await client.PostAsync("/api/auth/refresh", null);
        refreshed.StatusCode.Should().Be(HttpStatusCode.OK);
        var rotated = CookieValue(refreshed);
        rotated.Should().NotBe(original);

        // Alguien presenta el token viejo: se revoca toda la sesión, incluido el token nuevo.
        using var attacker = fixture.ClientFor(tenant.Slug);
        var reuse = await SendWithCookie(attacker, original);
        reuse.StatusCode.Should().Be(HttpStatusCode.Unauthorized);

        var legit = await SendWithCookie(attacker, rotated);
        legit.StatusCode.Should().Be(HttpStatusCode.Unauthorized);
    }

    [Fact]
    public async Task Logout_RevocaElRefreshToken()
    {
        var tenant = await fixture.CreateTenantAsync();
        using var client = fixture.ClientFor(tenant.Slug);
        var login = await client.PostAsJsonAsync("/api/auth/login", new LoginRequest(tenant.OwnerEmail, tenant.OwnerPassword));
        var token = CookieValue(login);

        (await client.PostAsync("/api/auth/logout", null)).StatusCode.Should().Be(HttpStatusCode.NoContent);

        using var other = fixture.ClientFor(tenant.Slug);
        (await SendWithCookie(other, token)).StatusCode.Should().Be(HttpStatusCode.Unauthorized);
    }

    [Fact]
    public async Task MismoCorreoEnDosTenants_SonUsuariosIndependientes()
    {
        var email = $"compartido-{Guid.NewGuid():N}@correo.test";
        var acme = await fixture.CreateTenantAsync(ownerEmail: email);
        var andina = await fixture.CreateTenantAsync(ownerEmail: email);

        using var acmeClient = await fixture.LoginAsync(acme);
        using var andinaClient = await fixture.LoginAsync(andina);

        var acmeMe = await acmeClient.GetFromJsonAsync<MeDto>("/api/me");
        var andinaMe = await andinaClient.GetFromJsonAsync<MeDto>("/api/me");
        acmeMe!.Id.Should().NotBe(andinaMe!.Id);
        acmeMe.Tenant.Slug.Should().Be(acme.Slug);
        andinaMe.Tenant.Slug.Should().Be(andina.Slug);
    }

    private static async Task<HttpResponseMessage> SendWithCookie(HttpClient client, string refreshToken)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, "/api/auth/refresh");
        request.Headers.Add("Cookie", $"{AuthEndpoints.RefreshCookie}={refreshToken}");
        return await client.SendAsync(request);
    }

    private static string CookieValue(HttpResponseMessage response)
    {
        var header = response.Headers.GetValues("Set-Cookie").Single(c => c.StartsWith(AuthEndpoints.RefreshCookie + "=", StringComparison.Ordinal));
        return header.Split(';')[0][(AuthEndpoints.RefreshCookie.Length + 1)..];
    }

    private static async Task<string?> Detail(HttpResponseMessage response) =>
        (await response.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("detail").GetString();
}
