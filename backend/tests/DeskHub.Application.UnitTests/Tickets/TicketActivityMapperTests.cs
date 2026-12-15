using System.Text.Json;
using DeskHub.Application.Features.Tickets;
using DeskHub.Domain.Common;
using DeskHub.Domain.Sla;
using DeskHub.Domain.Tickets;

namespace DeskHub.Application.UnitTests.Tickets;

public sealed class TicketActivityMapperTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 14, 9, 0, 0, TimeSpan.Zero);
    private static readonly Guid Agente = Guid.NewGuid();

    [Fact]
    public void CadaEvento_ProduceSuTipoActorYDatos()
    {
        var cliente = Guid.NewGuid();
        var otroEquipo = Guid.NewGuid();
        var ticket = Ticket.Create("Sin acceso", "Error 500", cliente, teamId: null, SlaPolicy.CreateDefault(), cliente, Now);
        ticket.Assign(Agente, Agente, automatic: true, Now);
        ticket.ChangePriority(TicketPriority.High, SlaPolicy.CreateDefault(), Agente, Now);
        ticket.MoveToTeam(otroEquipo, SlaPolicy.CreateDefault(), Agente, Now);
        ticket.ReplaceTags(["vip"], Agente, Now);
        var nota = ticket.AddComment(Agente, authorIsAgent: true, "Nota", isInternal: true, Now);
        ticket.AddAttachment(nota.Id, "log.txt", "text/plain", 3, "k", Agente, Now);

        var actividades = ticket.DomainEvents.Select(TicketActivityMapper.Map).ToList();

        actividades.Should().AllSatisfy(a =>
        {
            a.Should().NotBeNull();
            a!.TicketId.Should().Be(ticket.Id);
            a.OccurredAt.Should().Be(Now);
        });
        actividades.Select(a => (a!.Type, a.ActorId)).Should().Equal(
            (TicketActivityType.Created, cliente),
            (TicketActivityType.Assigned, Agente),
            (TicketActivityType.StatusChanged, Agente),
            (TicketActivityType.PriorityChanged, Agente),
            (TicketActivityType.TeamChanged, Agente),
            (TicketActivityType.TagsChanged, Agente),
            (TicketActivityType.CommentAdded, Agente),
            (TicketActivityType.AttachmentAdded, Agente));

        Data(actividades[0]).GetProperty("subject").GetString().Should().Be("Sin acceso");
        Data(actividades[1]).GetProperty("to").GetGuid().Should().Be(Agente);
        Data(actividades[1]).GetProperty("automatic").GetBoolean().Should().BeTrue();
        Data(actividades[2]).GetProperty("from").GetString().Should().Be("New");
        Data(actividades[2]).GetProperty("to").GetString().Should().Be("Open");
        Data(actividades[3]).GetProperty("to").GetString().Should().Be("High");
        Data(actividades[4]).GetProperty("to").GetGuid().Should().Be(otroEquipo);
        Data(actividades[5]).GetProperty("tags")[0].GetString().Should().Be("vip");
        Data(actividades[6]).GetProperty("isInternal").GetBoolean().Should().BeTrue();
        Data(actividades[7]).GetProperty("fileName").GetString().Should().Be("log.txt");
        Data(actividades[7]).GetProperty("isInternal").GetBoolean().Should().BeTrue();
    }

    [Fact]
    public void EventoAjenoAlTicket_NoDejaActividad() =>
        TicketActivityMapper.Map(new OtroEvento(Now)).Should().BeNull();

    private static JsonElement Data(TicketActivity? activity) => JsonElement.Parse(activity!.Data!);

    private sealed record OtroEvento(DateTimeOffset OccurredAt) : IDomainEvent;
}
