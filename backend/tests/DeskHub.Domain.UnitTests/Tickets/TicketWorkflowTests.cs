using DeskHub.Domain.Common;
using DeskHub.Domain.Sla;
using DeskHub.Domain.Tickets;

namespace DeskHub.Domain.UnitTests.Tickets;

/// <summary>Las 20 transiciones ordenadas aplicadas con <see cref="Ticket.ChangeStatus"/>, y las reglas de Cerrado.</summary>
public sealed class TicketWorkflowTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 14, 9, 0, 0, TimeSpan.Zero);
    private static readonly Guid Actor = Guid.NewGuid();

    private static readonly HashSet<(TicketStatus, TicketStatus)> Permitidas =
    [
        (TicketStatus.New, TicketStatus.Open),
        (TicketStatus.New, TicketStatus.Pending),
        (TicketStatus.New, TicketStatus.Resolved),
        (TicketStatus.Open, TicketStatus.Pending),
        (TicketStatus.Open, TicketStatus.Resolved),
        (TicketStatus.Pending, TicketStatus.Open),
        (TicketStatus.Pending, TicketStatus.Resolved),
        (TicketStatus.Resolved, TicketStatus.Open),
        (TicketStatus.Resolved, TicketStatus.Closed),
    ];

    public static TheoryData<TicketStatus, TicketStatus> Pares()
    {
        var data = new TheoryData<TicketStatus, TicketStatus>();
        foreach (var from in Enum.GetValues<TicketStatus>())
        {
            foreach (var to in Enum.GetValues<TicketStatus>().Where(to => to != from))
            {
                data.Add(from, to);
            }
        }

        return data;
    }

    [Fact]
    public void Pares_SonVeinte() => Pares().Count.Should().Be(20);

    [Theory]
    [MemberData(nameof(Pares))]
    public void ChangeStatus_AplicaCadaTransicionORechazaConMensajeEnEspanol(TicketStatus from, TicketStatus to)
    {
        var ticket = TicketEn(from);
        ticket.ClearDomainEvents();
        var at = Now.AddHours(5);

        var act = () => ticket.ChangeStatus(to, Actor, at);

        if (!Permitidas.Contains((from, to)))
        {
            act.Should().Throw<DomainException>().WithMessage(
                $"No se puede pasar un ticket de '{TicketStateMachine.DisplayName(from)}' a '{TicketStateMachine.DisplayName(to)}'.");
            ticket.Status.Should().Be(from);
            ticket.DomainEvents.Should().BeEmpty();
            return;
        }

        act();

        ticket.Status.Should().Be(to);
        ticket.UpdatedAt.Should().Be(at);
        ticket.DomainEvents.Should().ContainSingle().Which.Should().BeEquivalentTo(
            new { From = from, To = to, ActorId = (Guid?)Actor, OccurredAt = at },
            o => o.ExcludingMissingMembers());

        switch (to)
        {
            case TicketStatus.Resolved:
                ticket.ResolvedAt.Should().Be(at);
                ticket.Sla.IsPaused.Should().BeTrue();
                break;
            case TicketStatus.Closed:
                ticket.ClosedAt.Should().Be(at);
                break;
            case TicketStatus.Open:
                ticket.ResolvedAt.Should().BeNull();
                ticket.Sla.IsPaused.Should().BeFalse();
                break;
            case TicketStatus.Pending:
                ticket.Sla.IsPaused.Should().BeTrue();
                break;
        }
    }

    [Theory]
    [InlineData(TicketStatus.New)]
    [InlineData(TicketStatus.Open)]
    [InlineData(TicketStatus.Closed)]
    public void ChangeStatus_AlMismoEstado_NoHaceNada(TicketStatus status)
    {
        var ticket = TicketEn(status);
        ticket.ClearDomainEvents();
        var updated = ticket.UpdatedAt;

        ticket.ChangeStatus(status, Actor, Now.AddDays(1));

        ticket.UpdatedAt.Should().Be(updated);
        ticket.DomainEvents.Should().BeEmpty();
    }

    public static TheoryData<string, Action<Ticket>> OperacionesSobreCerrado() => new()
    {
        { "prioridad", t => t.ChangePriority(TicketPriority.High, SlaPolicy.CreateDefault(), Actor, Now) },
        { "equipo", t => t.MoveToTeam(Guid.NewGuid(), SlaPolicy.CreateDefault(), Actor, Now) },
        { "tags", t => t.ReplaceTags(["vip"], Actor, Now) },
        { "asignación", t => t.Assign(Guid.NewGuid(), Actor, automatic: false, Now) },
        { "comentario", t => t.AddComment(Actor, authorIsAgent: true, "Hola", isInternal: false, Now) },
        { "nota interna", t => t.AddComment(Actor, authorIsAgent: true, "Nota", isInternal: true, Now) },
        { "adjunto", t => t.AddAttachment(null, "a.pdf", "application/pdf", 10, "k", Actor, Now) },
    };

    [Theory]
    [MemberData(nameof(OperacionesSobreCerrado))]
    public void Cerrado_RechazaCadaOperacion(string operacion, Action<Ticket> act)
    {
        var ticket = TicketEn(TicketStatus.Closed);

        FluentActions.Invoking(() => act(ticket))
            .Should().Throw<DomainException>(operacion).WithMessage(Ticket.ClosedMessage);
    }

    [Fact]
    public void Create_RegistraElEventoConElActor()
    {
        var ticket = Ticket.Create("Asunto", "Descripción", Guid.NewGuid(), teamId: null, SlaPolicy.CreateDefault(), Actor, Now);

        ticket.DomainEvents.Should().ContainSingle().Which.Should().BeOfType<TicketCreated>()
            .Which.ActorId.Should().Be(Actor);
    }

    internal static Ticket TicketEn(TicketStatus status)
    {
        var ticket = Ticket.Create("Asunto", "Descripción", Guid.NewGuid(), teamId: null, SlaPolicy.CreateDefault(), Actor, Now);
        TicketStatus[] camino = status switch
        {
            TicketStatus.New => [],
            TicketStatus.Open => [TicketStatus.Open],
            TicketStatus.Pending => [TicketStatus.Pending],
            TicketStatus.Resolved => [TicketStatus.Resolved],
            TicketStatus.Closed => [TicketStatus.Resolved, TicketStatus.Closed],
            _ => throw new ArgumentOutOfRangeException(nameof(status)),
        };

        foreach (var paso in camino)
        {
            ticket.ChangeStatus(paso, Actor, Now.AddHours(1));
        }

        return ticket;
    }
}
