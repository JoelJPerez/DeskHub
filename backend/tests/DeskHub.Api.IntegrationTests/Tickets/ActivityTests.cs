using System.Net;
using System.Net.Http.Json;
using DeskHub.Api.IntegrationTests.Infrastructure;
using DeskHub.Application.Features.Tickets;
using DeskHub.Domain.Tickets;

namespace DeskHub.Api.IntegrationTests.Tickets;

public sealed class ActivityTests(DeskHubFixture fixture)
{
    [Fact]
    public async Task Timeline_RegistraCadaCambioEnOrden_ConActorYDatos()
    {
        await using var s = await TicketScenario.CreateAsync(fixture);
        var ticket = await s.CustomerTicketAsync();
        (await s.AgentClient.PatchAsJsonAsync($"/api/tickets/{ticket.Id}", new { priority = "High", tags = new[] { "vip" } })).EnsureSuccessStatusCode();
        var comment = await (await s.AgentClient.PostAsJsonAsync($"/api/tickets/{ticket.Id}/comments", new { body = "Hola" }))
            .ShouldBeAsync<CommentDto>(HttpStatusCode.Created);
        (await s.AgentClient.PostAsJsonAsync($"/api/tickets/{ticket.Id}/status", new { status = "Resolved" })).EnsureSuccessStatusCode();

        var timeline = await (await s.AgentClient.GetAsync($"/api/tickets/{ticket.Id}/activity")).ShouldBeAsync<List<ActivityDto>>(HttpStatusCode.OK);

        timeline.Select(a => a.Type).Should().Equal(
            TicketActivityType.Created,
            TicketActivityType.PriorityChanged,
            TicketActivityType.TagsChanged,
            TicketActivityType.CommentAdded,
            TicketActivityType.StatusChanged,
            TicketActivityType.StatusChanged);
        timeline[0].Actor!.FullName.Should().Be("Carlos Cliente");
        timeline[1].Actor!.FullName.Should().Be("Laura Agente");
        timeline[1].Data!.Value.GetProperty("to").GetString().Should().Be("High");
        timeline[3].Data!.Value.GetProperty("commentId").GetGuid().Should().Be(comment.Id, "la actividad del comentario nuevo lleva su Id");
        timeline[4].Data!.Value.GetProperty("to").GetString().Should().Be("Open", "la primera respuesta abrió el ticket");
        timeline[5].Data!.Value.GetProperty("to").GetString().Should().Be("Resolved");
    }

    [Fact]
    public async Task Timeline_EsSoloParaAgentes()
    {
        await using var s = await TicketScenario.CreateAsync(fixture);
        var ticket = await s.CustomerTicketAsync();

        await (await s.CustomerClient.GetAsync($"/api/tickets/{ticket.Id}/activity")).ShouldBeProblemAsync(HttpStatusCode.Forbidden);
        await (await s.AgentClient.GetAsync($"/api/tickets/{Guid.NewGuid()}/activity")).ShouldBeProblemAsync(HttpStatusCode.NotFound);
    }
}
