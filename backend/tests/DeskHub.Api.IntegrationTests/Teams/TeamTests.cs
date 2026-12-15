using System.Net;
using System.Net.Http.Json;
using DeskHub.Api.Endpoints;
using DeskHub.Api.ErrorHandling;
using DeskHub.Api.IntegrationTests.Infrastructure;
using DeskHub.Application.Features.Auth;
using DeskHub.Application.Features.Teams;
using DeskHub.Domain.Tickets;
using DeskHub.Infrastructure.Persistence.Tenants;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace DeskHub.Api.IntegrationTests.Teams;

public sealed class TeamTests(DeskHubFixture fixture)
{
    [Fact]
    public async Task Crud_DeEquipos_ConMiembros()
    {
        var tenant = await fixture.CreateTenantAsync();
        var agent = await fixture.CreateUserAsync(tenant, "Agent", "Laura Agente");
        using var owner = await fixture.LoginAsync(tenant);

        var team = await (await owner.PostAsJsonAsync("/api/teams", new TeamRequest("Facturación", " Cobros ", AutoAssign: true)))
            .ShouldBeAsync<TeamDto>(HttpStatusCode.Created);
        team.Description.Should().Be("Cobros");
        team.AutoAssign.Should().BeTrue();
        team.IsDefault.Should().BeFalse();

        (await owner.PostAsJsonAsync($"/api/teams/{team.Id}/members", new AddTeamMemberRequest(agent.Id))).StatusCode.Should().Be(HttpStatusCode.NoContent);
        await (await owner.PostAsJsonAsync($"/api/teams/{team.Id}/members", new AddTeamMemberRequest(agent.Id)))
            .ShouldBeProblemAsync(HttpStatusCode.UnprocessableEntity);

        var updated = await (await owner.PutAsJsonAsync($"/api/teams/{team.Id}", new TeamRequest("Cobros", null, AutoAssign: false)))
            .ShouldBeAsync<TeamDto>(HttpStatusCode.OK);
        updated.Name.Should().Be("Cobros");
        updated.Members.Should().ContainSingle().Which.Should().Match<TeamMemberDto>(m => m.FullName == "Laura Agente" && m.IsAvailable);

        var all = await owner.GetFromJsonAsync<List<TeamDto>>("/api/teams");
        all!.Select(t => (t.Name, t.IsDefault)).Should().Equal(("Cobros", false), ("Soporte", true));

        (await owner.DeleteAsync($"/api/teams/{team.Id}/members/{agent.Id}")).StatusCode.Should().Be(HttpStatusCode.NoContent);
        await (await owner.DeleteAsync($"/api/teams/{team.Id}/members/{agent.Id}")).ShouldBeProblemAsync(HttpStatusCode.NotFound);
        (await owner.DeleteAsync($"/api/teams/{team.Id}")).StatusCode.Should().Be(HttpStatusCode.NoContent);
        (await owner.GetFromJsonAsync<List<TeamDto>>("/api/teams")).Should().ContainSingle();
    }

    [Fact]
    public async Task NombreRepetido_Da409()
    {
        var tenant = await fixture.CreateTenantAsync();
        using var owner = await fixture.LoginAsync(tenant);

        await (await owner.PostAsJsonAsync("/api/teams", new TeamRequest("Soporte", null, false))).ShouldBeProblemAsync(HttpStatusCode.Conflict);
    }

    [Fact]
    public async Task AutoAssign_EnPlanFree_Da403ConType()
    {
        var tenant = await fixture.CreateTenantAsync(plan: "free");
        using var owner = await fixture.LoginAsync(tenant);

        var problem = await (await owner.PostAsJsonAsync("/api/teams", new TeamRequest("Ventas", null, AutoAssign: true)))
            .ShouldBeProblemAsync(HttpStatusCode.Forbidden);

        problem.GetProperty("type").GetString().Should().Be(GlobalExceptionHandler.PlanFeatureUnavailableType);
        problem.GetProperty("feature").GetString().Should().Be("roundRobinAssignment");
        (await owner.PostAsJsonAsync("/api/teams", new TeamRequest("Ventas", null, AutoAssign: false))).StatusCode
            .Should().Be(HttpStatusCode.Created, "los equipos sí están en el plan Free");
    }

    [Fact]
    public async Task BorrarElEquipoPorDefecto_OUnoConTickets_Da422()
    {
        var tenant = await fixture.CreateTenantAsync();
        using var owner = await fixture.LoginAsync(tenant);
        var soporte = (await owner.GetFromJsonAsync<List<TeamDto>>("/api/teams"))!.Single();
        var ventas = await (await owner.PostAsJsonAsync("/api/teams", new TeamRequest("Ventas", null, false))).ShouldBeAsync<TeamDto>(HttpStatusCode.Created);

        await using (var scope = await DeskHubFixture.TenantScopeAsync(fixture.Factory.Services, tenant.Slug))
        {
            var db = scope.ServiceProvider.GetRequiredService<TenantDbContext>();
            var requester = await db.Users.FirstAsync(TestContext.Current.CancellationToken);
            var policy = await db.SlaPolicies.FirstAsync(TestContext.Current.CancellationToken);
            db.Tickets.Add(Ticket.Create("Asunto", "Descripción", requester.Id, ventas.Id, policy, null, DateTimeOffset.UtcNow));
            await db.SaveChangesAsync(TestContext.Current.CancellationToken);
        }

        (await (await owner.DeleteAsync($"/api/teams/{soporte.Id}")).ShouldBeProblemAsync(HttpStatusCode.UnprocessableEntity))
            .GetProperty("detail").GetString().Should().Contain("equipo por defecto");
        (await (await owner.DeleteAsync($"/api/teams/{ventas.Id}")).ShouldBeProblemAsync(HttpStatusCode.UnprocessableEntity))
            .GetProperty("detail").GetString().Should().Contain("con tickets");
    }

    [Fact]
    public async Task SoloAgentesActivosPuedenSerMiembros()
    {
        var tenant = await fixture.CreateTenantAsync();
        var customer = await fixture.CreateUserAsync(tenant, "Customer");
        using var owner = await fixture.LoginAsync(tenant);
        var soporte = (await owner.GetFromJsonAsync<List<TeamDto>>("/api/teams"))!.Single();

        foreach (var userId in new[] { customer.Id, Guid.NewGuid() })
        {
            (await (await owner.PostAsJsonAsync($"/api/teams/{soporte.Id}/members", new AddTeamMemberRequest(userId)))
                .ShouldBeProblemAsync(HttpStatusCode.UnprocessableEntity))
                .GetProperty("detail").GetString().Should().Be("Solo se pueden agregar agentes activos del helpdesk.");
        }
    }

    [Fact]
    public async Task Disponibilidad_SeAplicaATodosLosEquipos_YLaHeredaUnEquipoNuevo()
    {
        var tenant = await fixture.CreateTenantAsync();
        var agent = await fixture.CreateUserAsync(tenant, "Agent");
        using var owner = await fixture.LoginAsync(tenant);
        using var client = await fixture.LoginAsync(tenant, agent);
        var soporte = (await owner.GetFromJsonAsync<List<TeamDto>>("/api/teams"))!.Single();

        (await client.GetFromJsonAsync<MeDto>("/api/me"))!.IsAvailable.Should().BeNull("todavía no está en ningún equipo");
        await (await client.PutAsJsonAsync("/api/me/availability", new { isAvailable = false })).ShouldBeProblemAsync(HttpStatusCode.UnprocessableEntity);

        (await owner.PostAsJsonAsync($"/api/teams/{soporte.Id}/members", new AddTeamMemberRequest(agent.Id))).EnsureSuccessStatusCode();
        (await client.PutAsJsonAsync("/api/me/availability", new { isAvailable = false })).StatusCode.Should().Be(HttpStatusCode.NoContent);

        var ventas = await (await owner.PostAsJsonAsync("/api/teams", new TeamRequest("Ventas", null, false))).ShouldBeAsync<TeamDto>(HttpStatusCode.Created);
        (await owner.PostAsJsonAsync($"/api/teams/{ventas.Id}/members", new AddTeamMemberRequest(agent.Id))).EnsureSuccessStatusCode();

        (await client.GetFromJsonAsync<MeDto>("/api/me"))!.IsAvailable.Should().BeFalse();
        (await owner.GetFromJsonAsync<List<TeamDto>>("/api/teams"))!.SelectMany(t => t.Members).Where(m => m.UserId == agent.Id)
            .Should().HaveCount(2).And.OnlyContain(m => !m.IsAvailable);

        (await client.PutAsJsonAsync("/api/me/availability", new { isAvailable = true })).EnsureSuccessStatusCode();
        (await client.GetFromJsonAsync<MeDto>("/api/me"))!.IsAvailable.Should().BeTrue();
    }

    [Fact]
    public async Task Agente_VeLosEquiposPeroNoLosAdministra()
    {
        var tenant = await fixture.CreateTenantAsync();
        var agent = await fixture.CreateUserAsync(tenant, "Agent");
        using var client = await fixture.LoginAsync(tenant, agent);

        (await client.GetAsync("/api/teams")).StatusCode.Should().Be(HttpStatusCode.OK);
        await (await client.PostAsJsonAsync("/api/teams", new TeamRequest("X", null, false))).ShouldBeProblemAsync(HttpStatusCode.Forbidden);
    }
}
