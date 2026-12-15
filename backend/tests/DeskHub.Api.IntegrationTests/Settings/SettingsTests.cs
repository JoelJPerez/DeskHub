using System.Net;
using System.Net.Http.Json;
using DeskHub.Api.IntegrationTests.Infrastructure;
using DeskHub.Application.Features.Settings;

namespace DeskHub.Api.IntegrationTests.Settings;

public sealed class SettingsTests(DeskHubFixture fixture)
{
    [Fact]
    public async Task Ajustes_SeLeenYSeActualizan()
    {
        var tenant = await fixture.CreateTenantAsync();
        using var owner = await fixture.LoginAsync(tenant);
        var current = await owner.GetFromJsonAsync<SettingsDto>("/api/settings");
        current!.AllowCustomerSignup.Should().BeTrue();
        current.TimeZone.Should().Be("America/Bogota");

        var updated = await (await owner.PutAsJsonAsync("/api/settings", current with
        {
            DisplayName = "Soporte Acme",
            AllowCustomerSignup = false,
            AutoCloseResolvedAfterDays = 7,
            TimeZone = "Europe/Madrid",
        })).ShouldBeAsync<SettingsDto>(HttpStatusCode.OK);

        updated.Should().Be(current with { DisplayName = "Soporte Acme", AllowCustomerSignup = false, AutoCloseResolvedAfterDays = 7, TimeZone = "Europe/Madrid" });
        (await owner.GetFromJsonAsync<SettingsDto>("/api/settings")).Should().Be(updated);
    }

    [Theory]
    [InlineData("Hora/DeMarte")]
    [InlineData("SA Pacific Standard Time")]
    public async Task ZonaHorariaInvalida_Da400(string timeZone)
    {
        var tenant = await fixture.CreateTenantAsync();
        using var owner = await fixture.LoginAsync(tenant);
        var current = await owner.GetFromJsonAsync<SettingsDto>("/api/settings");

        var problem = await (await owner.PutAsJsonAsync("/api/settings", current! with { TimeZone = timeZone }))
            .ShouldBeProblemAsync(HttpStatusCode.BadRequest);

        problem.GetProperty("errors").GetProperty("timeZone")[0].GetString().Should().Contain("IANA");
    }

    [Fact]
    public async Task EquipoPorDefectoInexistente_Da422()
    {
        var tenant = await fixture.CreateTenantAsync();
        using var owner = await fixture.LoginAsync(tenant);
        var current = await owner.GetFromJsonAsync<SettingsDto>("/api/settings");

        await (await owner.PutAsJsonAsync("/api/settings", current! with { DefaultTeamId = Guid.NewGuid() }))
            .ShouldBeProblemAsync(HttpStatusCode.UnprocessableEntity);
    }

    [Fact]
    public async Task Agente_NoVeLosAjustes()
    {
        var tenant = await fixture.CreateTenantAsync();
        var agent = await fixture.CreateUserAsync(tenant, "Agent");
        using var client = await fixture.LoginAsync(tenant, agent);

        await (await client.GetAsync("/api/settings")).ShouldBeProblemAsync(HttpStatusCode.Forbidden);
    }
}
