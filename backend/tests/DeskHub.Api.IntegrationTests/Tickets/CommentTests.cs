using System.Net;
using System.Net.Http.Json;
using DeskHub.Api.IntegrationTests.Infrastructure;
using DeskHub.Application.Features.Tickets;
using DeskHub.Domain.Tickets;

namespace DeskHub.Api.IntegrationTests.Tickets;

public sealed class CommentTests(DeskHubFixture fixture)
{
    [Fact]
    public async Task PrimeraRespuestaDelAgente_AbreElTicket_YFijaLaPrimeraRespuesta()
    {
        await using var s = await TicketScenario.CreateAsync(fixture);
        var ticket = await s.CustomerTicketAsync();

        var comment = await (await s.AgentClient.PostAsJsonAsync($"/api/tickets/{ticket.Id}/comments", new { body = "Lo revisamos." }))
            .ShouldBeAsync<CommentDto>(HttpStatusCode.Created);

        comment.Author.FullName.Should().Be("Laura Agente");
        comment.IsInternal.Should().BeFalse();
        var detail = await TicketScenario.GetAsync(s.AgentClient, ticket.Id);
        detail.Status.Should().Be(TicketStatus.Open);
        detail.FirstRespondedAt.Should().Be(comment.CreatedAt);
    }

    [Fact]
    public async Task NotaInterna_NoLaVeElCliente_NiTieneEfectos()
    {
        await using var s = await TicketScenario.CreateAsync(fixture);
        var ticket = await s.CustomerTicketAsync();

        await (await s.AgentClient.PostAsJsonAsync($"/api/tickets/{ticket.Id}/comments", new { body = "Cliente VIP, revisar logs", isInternal = true }))
            .ShouldBeAsync<CommentDto>(HttpStatusCode.Created);
        await (await s.CustomerClient.PostAsJsonAsync($"/api/tickets/{ticket.Id}/comments", new { body = "¿Novedades?" }))
            .ShouldBeAsync<CommentDto>(HttpStatusCode.Created);

        var customerView = await TicketScenario.GetAsync(s.CustomerClient, ticket.Id);
        customerView.Comments.Select(c => c.Body).Should().Equal("¿Novedades?");
        customerView.Status.Should().Be(TicketStatus.New, "ni la nota interna ni la respuesta del solicitante en Nuevo cambian el estado");
        (await TicketScenario.GetAsync(s.AgentClient, ticket.Id)).Comments.Select(c => c.Body).Should().Equal("Cliente VIP, revisar logs", "¿Novedades?");
    }

    [Fact]
    public async Task Cliente_NoPuedeEscribirNotasInternas_NiComentarTicketsAjenos()
    {
        await using var s = await TicketScenario.CreateAsync(fixture);
        var ticket = await s.CustomerTicketAsync();

        await (await s.CustomerClient.PostAsJsonAsync($"/api/tickets/{ticket.Id}/comments", new { body = "x", isInternal = true }))
            .ShouldBeProblemAsync(HttpStatusCode.Forbidden);
        await (await s.OtherCustomerClient.PostAsJsonAsync($"/api/tickets/{ticket.Id}/comments", new { body = "x" }))
            .ShouldBeProblemAsync(HttpStatusCode.NotFound);
        await (await s.CustomerClient.PostAsJsonAsync($"/api/tickets/{ticket.Id}/comments", new { body = " " }))
            .ShouldBeProblemAsync(HttpStatusCode.BadRequest);
    }

    [Theory]
    [InlineData("Pending")]
    [InlineData("Resolved")]
    public async Task RespuestaDelCliente_ReabreElTicket(string status)
    {
        await using var s = await TicketScenario.CreateAsync(fixture);
        var ticket = await s.CustomerTicketAsync();
        (await s.AgentClient.PostAsJsonAsync($"/api/tickets/{ticket.Id}/status", new { status })).EnsureSuccessStatusCode();

        (await s.CustomerClient.PostAsJsonAsync($"/api/tickets/{ticket.Id}/comments", new { body = "Sigue fallando" })).EnsureSuccessStatusCode();

        (await TicketScenario.GetAsync(s.AgentClient, ticket.Id)).Status.Should().Be(TicketStatus.Open);
    }

    [Fact]
    public async Task TicketCerrado_NoAdmiteComentarios()
    {
        await using var s = await TicketScenario.CreateAsync(fixture);
        var ticket = await s.CustomerTicketAsync();
        foreach (var status in new[] { "Resolved", "Closed" })
        {
            (await s.AgentClient.PostAsJsonAsync($"/api/tickets/{ticket.Id}/status", new { status })).EnsureSuccessStatusCode();
        }

        (await (await s.CustomerClient.PostAsJsonAsync($"/api/tickets/{ticket.Id}/comments", new { body = "Hola" }))
            .ShouldBeProblemAsync(HttpStatusCode.UnprocessableEntity))
            .GetProperty("detail").GetString().Should().Be(Ticket.ClosedMessage);
    }
}
