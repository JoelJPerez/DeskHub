using System.Net;
using System.Net.Http.Json;
using DeskHub.Api.IntegrationTests.Infrastructure;
using DeskHub.Application.Features.Teams;
using DeskHub.Application.Features.Tickets;
using DeskHub.Domain.Sla;
using DeskHub.Domain.Tickets;
using DeskHub.Infrastructure.Persistence.Tenants;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace DeskHub.Api.IntegrationTests.Tickets;

public sealed class TicketTests(DeskHubFixture fixture)
{
    [Fact]
    public async Task Cliente_CreaUnTicket_EnNuevoNormalYEquipoPorDefecto_SinCamposDeAgente()
    {
        await using var s = await TicketScenario.CreateAsync(fixture);

        var created = await s.CustomerTicketAsync();
        var agentView = await TicketScenario.GetAsync(s.AgentClient, created.Id);

        created.Number.Should().Be(1);
        created.Status.Should().Be(TicketStatus.New);
        created.Priority.Should().Be(TicketPriority.Normal);
        created.Requester.FullName.Should().Be("Carlos Cliente");
        created.Team.Should().BeNull("el cliente no ve el equipo");
        created.Tags.Should().BeNull();
        created.Sla.Should().BeNull();
        agentView.Team!.Name.Should().Be("Soporte");
        agentView.Sla!.Status.Should().Be(SlaStatus.OnTrack);
        agentView.Tags.Should().BeEmpty();
    }

    [Fact]
    public async Task Agente_CreaEnNombreDeUnCliente_ConPrioridadEquipoYTags()
    {
        await using var s = await TicketScenario.CreateAsync(fixture);
        var ventas = await (await s.Owner.PostAsJsonAsync("/api/teams", new { name = "Ventas" })).ShouldBeAsync<TeamDto>(HttpStatusCode.Created);

        var ticket = await TicketScenario.CreateTicketAsync(s.AgentClient, new
        {
            subject = "Factura duplicada",
            description = "Llegó dos veces",
            requesterId = s.Customer.Id,
            priority = "Urgent",
            teamId = ventas.Id,
            tags = new[] { "Facturación", "VIP" },
        });

        ticket.Requester.Id.Should().Be(s.Customer.Id);
        ticket.Priority.Should().Be(TicketPriority.Urgent);
        ticket.Team!.Id.Should().Be(ventas.Id);
        ticket.Tags.Should().Equal("facturación", "vip");
        ticket.Sla!.FirstResponseDueAt.Should().BeCloseTo(ticket.CreatedAt.AddHours(1), TimeSpan.FromSeconds(1));
        (await TicketScenario.ListAsync(s.CustomerClient)).Items.Should().ContainSingle(t => t.Id == ticket.Id, "el cliente lo ve como suyo");
    }

    [Fact]
    public async Task Agente_ConSolicitanteQueNoEsCliente_Da422_YClienteConCamposDeAgente_Da403()
    {
        await using var s = await TicketScenario.CreateAsync(fixture);

        foreach (var requester in new[] { s.Agent.Id, Guid.NewGuid() })
        {
            (await (await s.AgentClient.PostAsJsonAsync("/api/tickets", new { subject = "A", description = "B", requesterId = requester }))
                .ShouldBeProblemAsync(HttpStatusCode.UnprocessableEntity))
                .GetProperty("detail").GetString().Should().Be(TicketReferences.RequesterInvalid);
        }

        await (await s.CustomerClient.PostAsJsonAsync("/api/tickets", new { subject = "A", description = "B", priority = "Urgent" }))
            .ShouldBeProblemAsync(HttpStatusCode.Forbidden);
        await (await s.AgentClient.PostAsJsonAsync("/api/tickets", new { subject = "A", description = "B", teamId = Guid.NewGuid() }))
            .ShouldBeProblemAsync(HttpStatusCode.UnprocessableEntity);
        await (await s.CustomerClient.PostAsJsonAsync("/api/tickets", new { subject = "", description = "B" }))
            .ShouldBeProblemAsync(HttpStatusCode.BadRequest);
    }

    [Fact]
    public async Task Cliente_SoloVeSusTickets_YUnoAjenoDa404()
    {
        await using var s = await TicketScenario.CreateAsync(fixture);
        var mine = await s.CustomerTicketAsync("Mío");
        var other = await TicketScenario.CreateTicketAsync(s.OtherCustomerClient, new { subject = "Ajeno", description = "X" });

        (await TicketScenario.ListAsync(s.CustomerClient)).Items.Select(t => t.Subject).Should().Equal("Mío");
        await (await s.CustomerClient.GetAsync($"/api/tickets/{other.Id}")).ShouldBeProblemAsync(HttpStatusCode.NotFound);
        (await TicketScenario.ListAsync(s.AgentClient)).Total.Should().Be(2);
        mine.Should().NotBeNull();
    }

    [Fact]
    public async Task Filtros_DeEstadoPrioridadAsignadoEquipoTagsYTexto()
    {
        await using var s = await TicketScenario.CreateAsync(fixture);
        var ventas = await (await s.Owner.PostAsJsonAsync("/api/teams", new { name = "Ventas" })).ShouldBeAsync<TeamDto>(HttpStatusCode.Created);
        var a = await TicketScenario.CreateTicketAsync(s.AgentClient, new { subject = "Pago 100% rechazado", description = "x", requesterId = s.Customer.Id, priority = "High", tags = new[] { "pagos", "vip" } });
        var b = await TicketScenario.CreateTicketAsync(s.AgentClient, new { subject = "Error_de_login", description = "y", requesterId = s.Customer.Id, teamId = ventas.Id, tags = new[] { "pagos" } });
        var c = await TicketScenario.CreateTicketAsync(s.AgentClient, new { subject = "Consulta", description = "Texto con login dentro", requesterId = s.Customer.Id, priority = "Low" });
        (await s.AgentClient.PostAsJsonAsync($"/api/tickets/{a.Id}/status", new { status = "Pending" })).EnsureSuccessStatusCode();
        await AssignAsync(s, b.Id, s.Agent.Id);

        async Task<IEnumerable<long>> Numbers(string query) => (await TicketScenario.ListAsync(s.AgentClient, query)).Items.Select(t => t.Number).Order();

        (await Numbers("?status=Pending")).Should().Equal(a.Number);
        (await Numbers("?status=new,pending")).Should().Equal(a.Number, c.Number);
        (await Numbers("?priority=High&priority=Low")).Should().Equal(a.Number, c.Number);
        (await Numbers("?assignee=me")).Should().Equal(b.Number);
        (await Numbers("?assignee=none")).Should().Equal(a.Number, c.Number);
        (await Numbers($"?teamId={ventas.Id}")).Should().Equal(b.Number);
        (await Numbers("?tags=pagos")).Should().Equal(a.Number, b.Number);
        (await Numbers("?tags=pagos,VIP")).Should().Equal(a.Number);
        (await Numbers("?q=login")).Should().Equal(b.Number, c.Number);
        (await Numbers($"?q=%23{c.Number}")).Should().Equal(c.Number);
        (await Numbers("?q=%25")).Should().Equal(a.Number);
        (await Numbers("?q=_")).Should().Equal(b.Number);
    }

    [Fact]
    public async Task Cliente_LosFiltrosDeAgenteSeIgnoran()
    {
        await using var s = await TicketScenario.CreateAsync(fixture);
        await s.CustomerTicketAsync();

        (await TicketScenario.ListAsync(s.CustomerClient, "?tags=secreto&assignee=me&sla=breached")).Total.Should().Be(1);
    }

    [Fact]
    public async Task FiltroSla_UsaLosVencimientos()
    {
        await using var s = await TicketScenario.CreateAsync(fixture);
        var breached = await s.CustomerTicketAsync("Vencido");
        var atRisk = await s.CustomerTicketAsync("En riesgo");
        var onTrack = await s.CustomerTicketAsync("Al día");
        var resolved = await s.CustomerTicketAsync("Resuelto");
        (await s.AgentClient.PostAsJsonAsync($"/api/tickets/{resolved.Id}/status", new { status = "Resolved" })).EnsureSuccessStatusCode();

        var schema = await s.SchemaAsync();
        await fixture.ExecuteAdminAsync($"""
            UPDATE [{schema}].[Tickets] SET [Sla_FirstResponseAtRiskAt] = DATEADD(hour, -2, SYSDATETIMEOFFSET()),
                [Sla_FirstResponseDueAt] = DATEADD(hour, -1, SYSDATETIMEOFFSET()) WHERE [Id] = '{breached.Id}';
            UPDATE [{schema}].[Tickets] SET [Sla_FirstResponseAtRiskAt] = DATEADD(hour, -1, SYSDATETIMEOFFSET()) WHERE [Id] = '{atRisk.Id}';
            """);

        async Task<IEnumerable<string>> Subjects(string sla) => (await TicketScenario.ListAsync(s.AgentClient, $"?sla={sla}")).Items.Select(t => t.Subject);

        (await Subjects("breached")).Should().Equal("Vencido");
        (await Subjects("atRisk")).Should().Equal("En riesgo");
        (await Subjects("onTrack")).Should().Equal("Al día");
        (await Subjects("met")).Should().Equal("Resuelto");
        (await Subjects("paused")).Should().BeEmpty();
        (await TicketScenario.GetAsync(s.AgentClient, breached.Id)).Sla!.Status.Should().Be(SlaStatus.Breached);
        onTrack.Should().NotBeNull();
    }

    [Fact]
    public async Task Orden_YPaginacion()
    {
        await using var s = await TicketScenario.CreateAsync(fixture);
        foreach (var priority in new[] { "Low", "Urgent", "Normal", "High" })
        {
            await TicketScenario.CreateTicketAsync(s.AgentClient, new { subject = priority, description = "x", requesterId = s.Customer.Id, priority });
        }

        (await TicketScenario.ListAsync(s.AgentClient, "?sort=-priority")).Items.Select(t => t.Subject).Should().Equal("Urgent", "High", "Normal", "Low");
        (await TicketScenario.ListAsync(s.AgentClient, "?sort=priority")).Items.Select(t => t.Subject).Should().Equal("Low", "Normal", "High", "Urgent");
        (await TicketScenario.ListAsync(s.AgentClient, "?sort=number")).Items.Select(t => t.Number).Should().Equal(1, 2, 3, 4);
        (await TicketScenario.ListAsync(s.AgentClient)).Items.Select(t => t.Number).Should().Equal([4, 3, 2, 1], "por defecto, el más reciente primero");

        var page2 = await TicketScenario.ListAsync(s.AgentClient, "?sort=number&pageSize=3&page=2");
        page2.Items.Select(t => t.Number).Should().Equal(4);
        page2.Total.Should().Be(4);

        var beyond = await TicketScenario.ListAsync(s.AgentClient, "?page=9");
        beyond.Items.Should().BeEmpty();
        beyond.Total.Should().Be(4);

        foreach (var bad in new[] { "?sort=subject", "?sort=--number", "?pageSize=0", "?pageSize=101", "?page=0", "?status=Borrado", "?priority=2" })
        {
            await (await s.AgentClient.GetAsync($"/api/tickets{bad}")).ShouldBeProblemAsync(HttpStatusCode.BadRequest);
        }
    }

    [Fact]
    public async Task Patch_CambiaPrioridadTagsYEquipo_YRecalculaElSla()
    {
        await using var s = await TicketScenario.CreateAsync(fixture);
        var ticket = await s.CustomerTicketAsync();
        var ventas = await (await s.Owner.PostAsJsonAsync("/api/teams", new { name = "Ventas" })).ShouldBeAsync<TeamDto>(HttpStatusCode.Created);

        var updated = await (await s.AgentClient.PatchAsJsonAsync($"/api/tickets/{ticket.Id}", new { priority = "Urgent", tags = new[] { "caído" }, teamId = ventas.Id }))
            .ShouldBeAsync<TicketDetailDto>(HttpStatusCode.OK);

        updated.Priority.Should().Be(TicketPriority.Urgent);
        updated.Tags.Should().Equal("caído");
        updated.Team!.Name.Should().Be("Ventas");
        updated.Sla!.ResolutionDueAt.Should().BeCloseTo(updated.CreatedAt.AddHours(4), TimeSpan.FromSeconds(1));

        await (await s.AgentClient.PatchAsJsonAsync($"/api/tickets/{ticket.Id}", new { })).ShouldBeProblemAsync(HttpStatusCode.BadRequest);
        await (await s.AgentClient.PatchAsJsonAsync($"/api/tickets/{ticket.Id}", new { tags = new[] { "con espacio" } })).ShouldBeProblemAsync(HttpStatusCode.UnprocessableEntity);
        await (await s.AgentClient.PatchAsJsonAsync($"/api/tickets/{Guid.NewGuid()}", new { priority = "Low" })).ShouldBeProblemAsync(HttpStatusCode.NotFound);
        await (await s.CustomerClient.PatchAsJsonAsync($"/api/tickets/{ticket.Id}", new { priority = "Low" })).ShouldBeProblemAsync(HttpStatusCode.Forbidden);
    }

    [Fact]
    public async Task Estado_TransicionesValidasEInvalidas()
    {
        await using var s = await TicketScenario.CreateAsync(fixture);
        var ticket = await s.CustomerTicketAsync();

        async Task<HttpResponseMessage> Status(string status) => await s.AgentClient.PostAsJsonAsync($"/api/tickets/{ticket.Id}/status", new { status });

        (await (await Status("Resolved")).ShouldBeAsync<TicketDetailDto>(HttpStatusCode.OK)).ResolvedAt.Should().NotBeNull();
        (await (await Status("Pending")).ShouldBeProblemAsync(HttpStatusCode.UnprocessableEntity))
            .GetProperty("detail").GetString().Should().Be("No se puede pasar un ticket de 'Resuelto' a 'En espera'.");
        (await (await Status("Closed")).ShouldBeAsync<TicketDetailDto>(HttpStatusCode.OK)).ClosedAt.Should().NotBeNull();
        (await (await Status("Open")).ShouldBeProblemAsync(HttpStatusCode.UnprocessableEntity))
            .GetProperty("detail").GetString().Should().StartWith("No se puede pasar un ticket de 'Cerrado'");
        await (await s.AgentClient.PatchAsJsonAsync($"/api/tickets/{ticket.Id}", new { priority = "High" })).ShouldBeProblemAsync(HttpStatusCode.UnprocessableEntity);
        await (await Status("Archivado")).ShouldBeProblemAsync(HttpStatusCode.BadRequest);
    }

    [Fact]
    public async Task DosContextos_GuardandoLaMismaVersion_DanConflicto()
    {
        await using var s = await TicketScenario.CreateAsync(fixture);
        var ticket = await s.CustomerTicketAsync();
        var ct = TestContext.Current.CancellationToken;

        await using var scope1 = await DeskHubFixture.TenantScopeAsync(fixture.Factory.Services, s.Tenant.Slug);
        await using var scope2 = await DeskHubFixture.TenantScopeAsync(fixture.Factory.Services, s.Tenant.Slug);
        var db1 = scope1.ServiceProvider.GetRequiredService<TenantDbContext>();
        var db2 = scope2.ServiceProvider.GetRequiredService<TenantDbContext>();
        var first = await db1.Tickets.SingleAsync(t => t.Id == ticket.Id, ct);
        var second = await db2.Tickets.SingleAsync(t => t.Id == ticket.Id, ct);

        first.ChangeStatus(TicketStatus.Open, null, DateTimeOffset.UtcNow);
        await db1.SaveChangesAsync(ct);
        second.ChangeStatus(TicketStatus.Pending, null, DateTimeOffset.UtcNow);

        await FluentActions.Awaiting(() => db2.SaveChangesAsync(ct)).Should().ThrowAsync<DbUpdateConcurrencyException>();
    }

    private static async Task AssignAsync(TicketScenario s, Guid ticketId, Guid agentId)
    {
        await using var scope = await DeskHubFixture.TenantScopeAsync(s.Fixture.Factory.Services, s.Tenant.Slug);
        var db = scope.ServiceProvider.GetRequiredService<TenantDbContext>();
        var ticket = await db.Tickets.SingleAsync(t => t.Id == ticketId);
        ticket.Assign(agentId, null, automatic: false, DateTimeOffset.UtcNow);
        await db.SaveChangesAsync();
    }
}
