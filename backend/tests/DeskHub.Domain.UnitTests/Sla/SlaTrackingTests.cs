using DeskHub.Domain.Sla;
using DeskHub.Domain.Tickets;

namespace DeskHub.Domain.UnitTests.Sla;

public sealed class SlaTrackingTests
{
    private static readonly DateTimeOffset T0 = new(2026, 12, 14, 8, 0, 0, TimeSpan.Zero);
    private static readonly Guid Agente = Guid.NewGuid();

    [Theory]
    [InlineData(TicketPriority.Urgent, 60, 240)]
    [InlineData(TicketPriority.High, 240, 1440)]
    [InlineData(TicketPriority.Normal, 480, 2880)]
    [InlineData(TicketPriority.Low, 1440, 7200)]
    public void Vencimientos_EInstantesDeRiesgo_PorPrioridad(TicketPriority prioridad, int primeraRespuesta, int resolucion)
    {
        var ticket = Nuevo();
        ticket.ChangePriority(prioridad, SlaPolicy.CreateDefault(), Agente, T0.AddMinutes(1));

        ticket.Sla.FirstResponseDueAt.Should().Be(T0.AddMinutes(primeraRespuesta));
        ticket.Sla.FirstResponseAtRiskAt.Should().Be(T0.AddMinutes(primeraRespuesta * 0.8));
        ticket.Sla.ResolutionDueAt.Should().Be(T0.AddMinutes(resolucion));
        ticket.Sla.ResolutionAtRiskAt.Should().Be(T0.AddMinutes(resolucion * 0.8));
    }

    [Fact]
    public void EnEspera_PausaLaResolucion_YAlReabrirCorreLosVencimientos()
    {
        var ticket = Nuevo();
        var due = ticket.Sla.ResolutionDueAt;
        var risk = ticket.Sla.ResolutionAtRiskAt;

        ticket.ChangeStatus(TicketStatus.Pending, Agente, T0.AddHours(2));
        ticket.ChangeStatus(TicketStatus.Open, Agente, T0.AddHours(5));

        ticket.Sla.PausedDuration.Should().Be(TimeSpan.FromHours(3));
        ticket.Sla.ResolutionDueAt.Should().Be(due!.Value.AddHours(3));
        ticket.Sla.ResolutionAtRiskAt.Should().Be(risk!.Value.AddHours(3));
        ticket.Sla.FirstResponseDueAt.Should().Be(T0.AddHours(8), "la primera respuesta no se pausa");
    }

    [Fact]
    public void Resuelto_TambienPausa_YUnaReaperturaNoNaceIncumplida()
    {
        var ticket = Respondido();
        ticket.ChangeStatus(TicketStatus.Resolved, Agente, T0.AddHours(10));

        ticket.ChangeStatus(TicketStatus.Open, Agente, T0.AddHours(100));

        ticket.Sla.ResolutionBreachedAt.Should().BeNull();
        ticket.SlaStatusAt(T0.AddHours(100)).Should().NotBe(SlaStatus.Breached);
    }

    [Fact]
    public void CambiarPrioridad_RecalculaDesdeLaCreacion_ConservandoLasPausas()
    {
        var ticket = Nuevo();
        ticket.ChangeStatus(TicketStatus.Pending, Agente, T0.AddHours(1));
        ticket.ChangeStatus(TicketStatus.Open, Agente, T0.AddHours(3));

        ticket.ChangePriority(TicketPriority.Urgent, SlaPolicy.CreateDefault(), Agente, T0.AddHours(4));

        ticket.Sla.FirstResponseDueAt.Should().Be(T0.AddHours(1));
        ticket.Sla.ResolutionDueAt.Should().Be(T0.AddHours(4 + 2));
    }

    [Fact]
    public void MoverDeEquipo_RecalculaConLaPoliticaNueva()
    {
        var ticket = Nuevo();
        ticket.ChangePriority(TicketPriority.Urgent, SlaPolicy.CreateDefault(), Agente, T0);

        ticket.MoveToTeam(Guid.NewGuid(), SlaPolicy.CreateDefault(), Agente, T0.AddMinutes(10));

        ticket.Sla.ResolutionDueAt.Should().Be(T0.AddHours(4));
        ticket.DomainEvents.OfType<TicketTeamChanged>().Should().ContainSingle();
    }

    [Fact]
    public void ResolverTarde_MarcaElIncumplimiento()
    {
        var ticket = Nuevo();

        ticket.ChangeStatus(TicketStatus.Resolved, Agente, T0.AddHours(49));

        ticket.Sla.ResolutionBreachedAt.Should().Be(T0.AddHours(49));
        ticket.SlaStatusAt(T0.AddHours(50)).Should().Be(SlaStatus.Breached);
    }

    [Fact]
    public void ResolverATiempo_EsCumplido()
    {
        var ticket = Nuevo();
        ticket.AddComment(Agente, authorIsAgent: true, "Hola", isInternal: false, T0.AddHours(1));

        ticket.ChangeStatus(TicketStatus.Resolved, Agente, T0.AddHours(5));

        ticket.SlaStatusAt(T0.AddDays(30)).Should().Be(SlaStatus.Met);
    }

    /// <summary>Escenarios: (horas desde la creación, prioridad, respondido, pausado desde, consulta, estado esperado).</summary>
    public static TheoryData<string, Func<Ticket>, double, SlaStatus> Escenarios() => new()
    {
        { "recién creado", Nuevo, 1, SlaStatus.OnTrack },
        { "primera respuesta en riesgo", Nuevo, 7, SlaStatus.AtRisk },
        { "primera respuesta vencida", Nuevo, 9, SlaStatus.Breached },
        { "respondido y lejos de la resolución", Respondido, 20, SlaStatus.OnTrack },
        { "resolución en riesgo", Respondido, 40, SlaStatus.AtRisk },
        { "resolución vencida", Respondido, 49, SlaStatus.Breached },
        { "en espera sin riesgo", EnEsperaDesdeLaHora2, 30, SlaStatus.Paused },
        { "en espera con la primera respuesta en riesgo", EnEsperaSinResponder, 7, SlaStatus.AtRisk },
        { "en espera con la primera respuesta vencida", EnEsperaSinResponder, 9, SlaStatus.Breached },
        { "pausado ya vencido", PausadoYaVencido, 60, SlaStatus.Breached },
        { "resuelto a tiempo", ResueltoATiempo, 100, SlaStatus.Met },
        { "cerrado a tiempo", CerradoATiempo, 100, SlaStatus.Met },
        { "resuelto tarde", ResueltoTarde, 100, SlaStatus.Breached },
        { "resuelto sin responder después de vencer la primera respuesta", ResueltoSinResponderTarde, 100, SlaStatus.Breached },
        { "resuelto sin responder antes de vencer la primera respuesta", ResueltoSinResponderATiempo, 100, SlaStatus.Met },
    };

    [Theory]
    [MemberData(nameof(Escenarios))]
    public void SlaStatusAt_YElFiltroSql_Coinciden(string escenario, Func<Ticket> crear, double horas, SlaStatus esperado)
    {
        var ticket = crear();
        var now = T0.AddHours(horas);

        ticket.SlaStatusAt(now).Should().Be(esperado, escenario);

        foreach (var status in Enum.GetValues<SlaStatus>())
        {
            var predicate = SlaStatusFilter.For(status, now).Compile();
            predicate(ticket).Should().Be(status == esperado, $"{escenario}: el filtro de {status} debe coincidir");
        }
    }

    private static Ticket Nuevo() =>
        Ticket.Create("Asunto", "Descripción", Guid.NewGuid(), teamId: null, SlaPolicy.CreateDefault(), actorId: null, T0);

    private static Ticket Respondido()
    {
        var ticket = Nuevo();
        ticket.AddComment(Agente, authorIsAgent: true, "Hola", isInternal: false, T0.AddHours(1));
        return ticket;
    }

    private static Ticket EnEsperaDesdeLaHora2()
    {
        var ticket = Respondido();
        ticket.ChangeStatus(TicketStatus.Pending, Agente, T0.AddHours(2));
        return ticket;
    }

    private static Ticket EnEsperaSinResponder()
    {
        var ticket = Nuevo();
        ticket.ChangeStatus(TicketStatus.Pending, Agente, T0.AddHours(1));
        return ticket;
    }

    private static Ticket PausadoYaVencido()
    {
        var ticket = Respondido();
        ticket.ChangeStatus(TicketStatus.Pending, Agente, T0.AddHours(50));
        return ticket;
    }

    private static Ticket ResueltoATiempo()
    {
        var ticket = Respondido();
        ticket.ChangeStatus(TicketStatus.Resolved, Agente, T0.AddHours(3));
        return ticket;
    }

    private static Ticket CerradoATiempo()
    {
        var ticket = ResueltoATiempo();
        ticket.ChangeStatus(TicketStatus.Closed, Agente, T0.AddHours(80));
        return ticket;
    }

    private static Ticket ResueltoSinResponderTarde()
    {
        var ticket = Nuevo();
        ticket.ChangeStatus(TicketStatus.Resolved, Agente, T0.AddHours(9));
        return ticket;
    }

    private static Ticket ResueltoSinResponderATiempo()
    {
        var ticket = Nuevo();
        ticket.ChangeStatus(TicketStatus.Resolved, Agente, T0.AddHours(2));
        return ticket;
    }

    private static Ticket ResueltoTarde()
    {
        var ticket = Respondido();
        ticket.ChangeStatus(TicketStatus.Resolved, Agente, T0.AddHours(60));
        return ticket;
    }
}
