using DeskHub.Domain.Common;
using DeskHub.Domain.Sla;
using DeskHub.Domain.Tickets;

namespace DeskHub.Domain.UnitTests.Tickets;

public sealed class TicketTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 9, 15, 0, 0, TimeSpan.Zero);

    public static TheoryData<TicketStatus, TicketStatus, bool> Transiciones()
    {
        var allowed = new HashSet<(TicketStatus, TicketStatus)>
        {
            (TicketStatus.New, TicketStatus.Open),
            (TicketStatus.New, TicketStatus.Pending),
            (TicketStatus.New, TicketStatus.Resolved),
            (TicketStatus.Open, TicketStatus.Pending),
            (TicketStatus.Open, TicketStatus.Resolved),
            (TicketStatus.Pending, TicketStatus.Open),
            (TicketStatus.Pending, TicketStatus.Resolved),
            (TicketStatus.Resolved, TicketStatus.Open),
            (TicketStatus.Resolved, TicketStatus.Closed),
        };

        var data = new TheoryData<TicketStatus, TicketStatus, bool>();
        foreach (var from in Enum.GetValues<TicketStatus>())
        {
            foreach (var to in Enum.GetValues<TicketStatus>().Where(to => to != from))
            {
                data.Add(from, to, allowed.Contains((from, to)));
            }
        }

        return data;
    }

    [Theory]
    [MemberData(nameof(Transiciones))]
    public void TablaDeTransiciones_CoincideConElCicloDeVida(TicketStatus from, TicketStatus to, bool permitida) =>
        TicketStateMachine.CanTransition(from, to).Should().Be(permitida);

    [Fact]
    public void Create_EntraComoNuevoConPrioridadNormalYVencimientosDeSla()
    {
        var ticket = Ticket.Create(" No puedo entrar ", "Me sale error 500", Guid.NewGuid(), teamId: null, SlaPolicy.CreateDefault(), actorId: null, Now);

        ticket.Subject.Should().Be("No puedo entrar");
        ticket.Status.Should().Be(TicketStatus.New);
        ticket.Priority.Should().Be(TicketPriority.Normal);
        ticket.Sla.FirstResponseDueAt.Should().Be(Now.AddHours(8));
        ticket.Sla.ResolutionDueAt.Should().Be(Now.AddHours(48));
    }

    [Fact]
    public void ChangeStatus_ResueltoYCerrado_RegistraLasFechas()
    {
        var ticket = NuevoTicket();

        ticket.ChangeStatus(TicketStatus.Resolved, null, Now.AddHours(1));
        ticket.ChangeStatus(TicketStatus.Closed, null, Now.AddHours(2));

        ticket.ResolvedAt.Should().Be(Now.AddHours(1));
        ticket.ClosedAt.Should().Be(Now.AddHours(2));
    }

    [Fact]
    public void ChangeStatus_Reapertura_LimpiaLaFechaDeResolucion()
    {
        var ticket = NuevoTicket();
        ticket.ChangeStatus(TicketStatus.Resolved, null, Now);

        ticket.ChangeStatus(TicketStatus.Open, null, Now.AddHours(1));

        ticket.ResolvedAt.Should().BeNull();
    }

    [Fact]
    public void ChangeStatus_DesdeCerrado_LanzaConMensajeEnEspanol()
    {
        var ticket = NuevoTicket();
        ticket.ChangeStatus(TicketStatus.Resolved, null, Now);
        ticket.ChangeStatus(TicketStatus.Closed, null, Now);

        FluentActions.Invoking(() => ticket.ChangeStatus(TicketStatus.Open, null, Now))
            .Should().Throw<DomainException>()
            .WithMessage("No se puede pasar un ticket de 'Cerrado' a 'Abierto'.");
    }

    [Fact]
    public void SlaPorDefecto_TieneObjetivosParaTodasLasPrioridades()
    {
        var policy = SlaPolicy.CreateDefault();

        policy.TargetFor(TicketPriority.Urgent).Should().Be(new SlaTarget(TicketPriority.Urgent, 60, 240));
        policy.Targets.Should().HaveCount(Enum.GetValues<TicketPriority>().Length);
        policy.AtRiskThresholdPercent.Should().Be(80);
    }

    private static Ticket NuevoTicket() =>
        Ticket.Create("Asunto", "Descripción", Guid.NewGuid(), teamId: null, SlaPolicy.CreateDefault(), actorId: null, Now);
}
