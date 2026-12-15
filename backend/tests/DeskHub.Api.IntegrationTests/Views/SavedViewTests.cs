using System.Net;
using System.Net.Http.Json;
using DeskHub.Api.ErrorHandling;
using DeskHub.Api.IntegrationTests.Infrastructure;
using DeskHub.Api.IntegrationTests.Tickets;
using DeskHub.Application.Features.Views;
using DeskHub.Domain.Tickets;

namespace DeskHub.Api.IntegrationTests.Views;

public sealed class SavedViewTests(DeskHubFixture fixture)
{
    [Fact]
    public async Task VistaPersonal_EsPrivada_YLaCompartidaLaVenLosAgentes()
    {
        await using var s = await TicketScenario.CreateAsync(fixture);
        var otherAgent = await fixture.CreateUserAsync(s.Tenant, "Agent", "Pedro Agente");
        using var otherClient = await fixture.LoginAsync(s.Tenant, otherAgent);

        var personal = await s.AgentClient.PostAsJsonAsync("/api/views", new { name = "Mis urgentes", filters = new { priority = new[] { "Urgent" } } })
            .ShouldBeAsync<SavedViewDto>(HttpStatusCode.Created);
        var shared = await s.Owner.PostAsJsonAsync("/api/views", new { name = "Sin asignar", filters = new { assignee = "None" }, sort = "-priority", isShared = true })
            .ShouldBeAsync<SavedViewDto>(HttpStatusCode.Created);

        personal.IsMine.Should().BeTrue();
        personal.Filters.Priority.Should().Equal(TicketPriority.Urgent);
        shared.IsShared.Should().BeTrue();

        var mine = await s.AgentClient.GetFromJsonAsync<List<SavedViewDto>>("/api/views", HttpAssertions.JsonOptions);
        mine!.Select(v => v.Name).Should().Equal("Mis urgentes", "Sin asignar");
        var theirs = await otherClient.GetFromJsonAsync<List<SavedViewDto>>("/api/views", HttpAssertions.JsonOptions);
        theirs!.Select(v => v.Name).Should().Equal("Sin asignar");

        await otherClient.PutAsJsonAsync($"/api/views/{personal.Id}", new { name = "X" }).ShouldBeProblemAsync(HttpStatusCode.NotFound);
        await otherClient.DeleteAsync($"/api/views/{personal.Id}").ShouldBeProblemAsync(HttpStatusCode.NotFound);
        await otherClient.GetAsync($"/api/tickets?viewId={personal.Id}").ShouldBeProblemAsync(HttpStatusCode.NotFound);
    }

    [Fact]
    public async Task Agente_NoComparteNiModificaVistasCompartidas()
    {
        await using var s = await TicketScenario.CreateAsync(fixture);
        var shared = await s.Owner.PostAsJsonAsync("/api/views", new { name = "Equipo", isShared = true })
            .ShouldBeAsync<SavedViewDto>(HttpStatusCode.Created);

        await s.AgentClient.PostAsJsonAsync("/api/views", new { name = "Mía para todos", isShared = true }).ShouldBeProblemAsync(HttpStatusCode.Forbidden);
        await s.AgentClient.PutAsJsonAsync($"/api/views/{shared.Id}", new { name = "Cambio" }).ShouldBeProblemAsync(HttpStatusCode.Forbidden);
        await s.AgentClient.DeleteAsync($"/api/views/{shared.Id}").ShouldBeProblemAsync(HttpStatusCode.Forbidden);
        await s.CustomerClient.GetAsync("/api/views").ShouldBeProblemAsync(HttpStatusCode.Forbidden);
    }

    [Fact]
    public async Task VistaCompartida_EnPlanFree_Da403ConType()
    {
        await using var s = await TicketScenario.CreateAsync(fixture, plan: "free");

        var problem = await s.Owner.PostAsJsonAsync("/api/views", new { name = "Equipo", isShared = true }).ShouldBeProblemAsync(HttpStatusCode.Forbidden);

        problem.GetProperty("type").GetString().Should().Be(GlobalExceptionHandler.PlanFeatureUnavailableType);
        problem.GetProperty("feature").GetString().Should().Be("sharedViews");
        (await s.Owner.PostAsJsonAsync("/api/views", new { name = "Personal" })).StatusCode.Should().Be(HttpStatusCode.Created);
    }

    [Fact]
    public async Task ViewId_AplicaLosFiltrosYElOrdenDeLaVista()
    {
        await using var s = await TicketScenario.CreateAsync(fixture);
        foreach (var (subject, priority) in new[] { ("Baja", "Low"), ("Urgente", "Urgent"), ("Alta", "High") })
        {
            await TicketScenario.CreateTicketAsync(s.AgentClient, new { subject, description = "x", requesterId = s.Customer.Id, priority });
        }

        var view = await s.AgentClient.PostAsJsonAsync("/api/views", new { name = "Importantes", filters = new { priority = new[] { "High", "Urgent" } }, sort = "-priority" })
            .ShouldBeAsync<SavedViewDto>(HttpStatusCode.Created);

        (await TicketScenario.ListAsync(s.AgentClient, $"?viewId={view.Id}&priority=Low")).Items.Select(t => t.Subject)
            .Should().Equal(["Urgente", "Alta"], "la vista reemplaza los filtros de la query");

        var updated = await s.AgentClient.PutAsJsonAsync($"/api/views/{view.Id}", new { name = "Solo bajas", filters = new { priority = new[] { "Low" } } })
            .ShouldBeAsync<SavedViewDto>(HttpStatusCode.OK);
        updated.Name.Should().Be("Solo bajas");
        (await TicketScenario.ListAsync(s.AgentClient, $"?viewId={view.Id}")).Items.Select(t => t.Subject).Should().Equal("Baja");

        (await s.AgentClient.DeleteAsync($"/api/views/{view.Id}")).StatusCode.Should().Be(HttpStatusCode.NoContent);
        await s.AgentClient.GetAsync($"/api/tickets?viewId={view.Id}").ShouldBeProblemAsync(HttpStatusCode.NotFound);
    }

    [Fact]
    public async Task Validacion_NombreYOrden()
    {
        await using var s = await TicketScenario.CreateAsync(fixture);

        var problem = await s.AgentClient.PostAsJsonAsync("/api/views", new { name = "", sort = "subject" }).ShouldBeProblemAsync(HttpStatusCode.BadRequest);

        problem.GetProperty("errors").GetProperty("name")[0].GetString().Should().Be("El nombre de la vista es obligatorio.");
        problem.GetProperty("errors").GetProperty("sort")[0].GetString().Should().StartWith("El orden debe ser uno de");
    }
}
