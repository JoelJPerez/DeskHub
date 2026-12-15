using System.Net;
using System.Net.Http.Json;
using DeskHub.Api.ErrorHandling;
using DeskHub.Api.IntegrationTests.Infrastructure;
using DeskHub.Application.Features.Teams;
using DeskHub.Application.Features.Tickets;
using DeskHub.Domain.Tickets;

namespace DeskHub.Api.IntegrationTests.Tickets;

public sealed class AssignmentTests(DeskHubFixture fixture)
{
    [Fact]
    public async Task Manual_AsignaReasignaYDesasigna()
    {
        await using var s = await TicketScenario.CreateAsync(fixture);
        var other = await fixture.CreateUserAsync(s.Tenant, "Agent", "Pedro Agente");
        var ticket = await s.CustomerTicketAsync();

        var assigned = await Assign(s.AgentClient, ticket.Id, new { assigneeId = s.Agent.Id }).ShouldBeAsync<TicketDetailDto>(HttpStatusCode.OK);
        assigned.Assignee!.FullName.Should().Be("Laura Agente");
        assigned.Status.Should().Be(TicketStatus.Open, "asignar un ticket nuevo lo abre");

        (await Assign(s.AgentClient, ticket.Id, new { assigneeId = other.Id }).ShouldBeAsync<TicketDetailDto>(HttpStatusCode.OK))
            .Assignee!.FullName.Should().Be("Pedro Agente");
        (await Assign(s.AgentClient, ticket.Id, new { assigneeId = (Guid?)null }).ShouldBeAsync<TicketDetailDto>(HttpStatusCode.OK))
            .Assignee.Should().BeNull();
    }

    [Fact]
    public async Task Manual_ANoAgente_Da422_YClienteDa403()
    {
        await using var s = await TicketScenario.CreateAsync(fixture);
        var ticket = await s.CustomerTicketAsync();

        foreach (var userId in new[] { s.Customer.Id, Guid.NewGuid() })
        {
            (await Assign(s.AgentClient, ticket.Id, new { assigneeId = userId }).ShouldBeProblemAsync(HttpStatusCode.UnprocessableEntity))
                .GetProperty("detail").GetString().Should().Be(TicketReferences.AssigneeInvalid);
        }

        await Assign(s.CustomerClient, ticket.Id, new { assigneeId = s.Agent.Id }).ShouldBeProblemAsync(HttpStatusCode.Forbidden);
        await Assign(s.AgentClient, ticket.Id, new { assigneeId = s.Agent.Id, auto = true }).ShouldBeProblemAsync(HttpStatusCode.BadRequest);
    }

    [Fact]
    public async Task RoundRobin_Alterna_YSaltaALosNoDisponibles()
    {
        await using var s = await TicketScenario.CreateAsync(fixture);
        var pedro = await fixture.CreateUserAsync(s.Tenant, "Agent", "Pedro Agente");
        var sofia = await fixture.CreateUserAsync(s.Tenant, "Agent", "Sofía Agente");
        var team = await CreateTeamAsync(s, autoAssign: false, s.Agent.Id, pedro.Id, sofia.Id);
        using (var sofiaClient = await fixture.LoginAsync(s.Tenant, sofia))
        {
            (await sofiaClient.PutAsJsonAsync("/api/me/availability", new { isAvailable = false })).EnsureSuccessStatusCode();
        }

        var assignees = new List<string>();
        for (var i = 0; i < 4; i++)
        {
            var ticket = await TicketScenario.CreateTicketAsync(s.AgentClient, new { subject = $"T{i}", description = "x", requesterId = s.Customer.Id, teamId = team.Id });
            var assigned = await Assign(s.AgentClient, ticket.Id, new { auto = true }).ShouldBeAsync<TicketDetailDto>(HttpStatusCode.OK);
            assignees.Add(assigned.Assignee!.FullName);
        }

        assignees.Should().NotContain("Sofía Agente");
        assignees.Distinct().Should().HaveCount(2);
        assignees[0].Should().NotBe(assignees[1]);
        assignees[2].Should().Be(assignees[0]);
        assignees[3].Should().Be(assignees[1]);
    }

    [Fact]
    public async Task RoundRobin_SinAgentesDisponibles_Da422()
    {
        await using var s = await TicketScenario.CreateAsync(fixture);
        var team = await CreateTeamAsync(s, autoAssign: false);
        var ticket = await TicketScenario.CreateTicketAsync(s.AgentClient, new { subject = "T", description = "x", requesterId = s.Customer.Id, teamId = team.Id });

        (await Assign(s.AgentClient, ticket.Id, new { auto = true }).ShouldBeProblemAsync(HttpStatusCode.UnprocessableEntity))
            .GetProperty("detail").GetString().Should().Be("No hay agentes disponibles en el equipo del ticket.");
    }

    [Fact]
    public async Task RoundRobin_EnPlanFree_Da403ConType()
    {
        await using var s = await TicketScenario.CreateAsync(fixture, plan: "free");
        var ticket = await s.CustomerTicketAsync();

        var problem = await Assign(s.AgentClient, ticket.Id, new { auto = true }).ShouldBeProblemAsync(HttpStatusCode.Forbidden);

        problem.GetProperty("type").GetString().Should().Be(GlobalExceptionHandler.PlanFeatureUnavailableType);
        problem.GetProperty("feature").GetString().Should().Be("roundRobinAssignment");
    }

    [Fact]
    public async Task EquipoConAutoAssign_AsignaAlCrear_YAlMoverElTicket()
    {
        await using var s = await TicketScenario.CreateAsync(fixture);
        var team = await CreateTeamAsync(s, autoAssign: true, s.Agent.Id);

        var created = await TicketScenario.CreateTicketAsync(s.AgentClient, new { subject = "Al crear", description = "x", requesterId = s.Customer.Id, teamId = team.Id });
        created.Assignee!.Id.Should().Be(s.Agent.Id);
        created.Status.Should().Be(TicketStatus.Open);

        var moved = await s.CustomerTicketAsync("Al mover");
        moved.Assignee.Should().BeNull();
        var patched = await (await s.AgentClient.PatchAsJsonAsync($"/api/tickets/{moved.Id}", new { teamId = team.Id })).ShouldBeAsync<TicketDetailDto>(HttpStatusCode.OK);
        patched.Assignee!.Id.Should().Be(s.Agent.Id);

        var timeline = await (await s.AgentClient.GetAsync($"/api/tickets/{moved.Id}/activity")).ShouldBeAsync<List<ActivityDto>>(HttpStatusCode.OK);
        var assignedActivity = timeline.Single(a => a.Type == TicketActivityType.Assigned);
        assignedActivity.Actor.Should().BeNull("la asignación automática la hace el sistema");
        assignedActivity.Data!.Value.GetProperty("automatic").GetBoolean().Should().BeTrue();
    }

    [Fact]
    public async Task RoundRobin_EnParalelo_NoRepiteAgente()
    {
        await using var s = await TicketScenario.CreateAsync(fixture);
        var agents = new List<Guid> { s.Agent.Id };
        for (var i = 0; i < 3; i++)
        {
            agents.Add((await fixture.CreateUserAsync(s.Tenant, "Agent")).Id);
        }

        var team = await CreateTeamAsync(s, autoAssign: true, [.. agents]);

        var created = await Task.WhenAll(Enumerable.Range(0, 4).Select(i =>
            TicketScenario.CreateTicketAsync(s.AgentClient, new { subject = $"P{i}", description = "x", requesterId = s.Customer.Id, teamId = team.Id })));

        created.Select(t => t.Assignee!.Id).Should().BeEquivalentTo(agents, "cada reclamo concurrente toma a un agente distinto");
    }

    [Fact]
    public async Task TicketCerrado_NoSeAsigna()
    {
        await using var s = await TicketScenario.CreateAsync(fixture);
        var ticket = await s.CustomerTicketAsync();
        foreach (var status in new[] { "Resolved", "Closed" })
        {
            (await s.AgentClient.PostAsJsonAsync($"/api/tickets/{ticket.Id}/status", new { status })).EnsureSuccessStatusCode();
        }

        await Assign(s.AgentClient, ticket.Id, new { assigneeId = s.Agent.Id }).ShouldBeProblemAsync(HttpStatusCode.UnprocessableEntity);
    }

    private static Task<HttpResponseMessage> Assign(HttpClient client, Guid ticketId, object body) =>
        client.PostAsJsonAsync($"/api/tickets/{ticketId}/assign", body);

    private static async Task<TeamDto> CreateTeamAsync(TicketScenario s, bool autoAssign, params Guid[] members)
    {
        var team = await (await s.Owner.PostAsJsonAsync("/api/teams", new { name = $"Equipo {Guid.NewGuid():N}"[..20], autoAssign }))
            .ShouldBeAsync<TeamDto>(HttpStatusCode.Created);
        foreach (var member in members)
        {
            (await s.Owner.PostAsJsonAsync($"/api/teams/{team.Id}/members", new { userId = member })).EnsureSuccessStatusCode();
        }

        return team;
    }
}
