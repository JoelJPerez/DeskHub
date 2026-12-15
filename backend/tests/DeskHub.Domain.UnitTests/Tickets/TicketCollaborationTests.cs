using DeskHub.Domain.Common;
using DeskHub.Domain.Sla;
using DeskHub.Domain.Tickets;

namespace DeskHub.Domain.UnitTests.Tickets;

/// <summary>Comentarios, asignación y tags.</summary>
public sealed class TicketCollaborationTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 14, 9, 0, 0, TimeSpan.Zero);
    private static readonly Guid Cliente = Guid.NewGuid();
    private static readonly Guid Agente = Guid.NewGuid();

    [Fact]
    public void PrimeraRespuestaDeUnAgente_FijaFirstRespondedAtYAbreElTicket()
    {
        var ticket = Nuevo();

        ticket.AddComment(Agente, authorIsAgent: true, "Lo revisamos", isInternal: false, Now.AddHours(1));
        ticket.AddComment(Agente, authorIsAgent: true, "Otra respuesta", isInternal: false, Now.AddHours(2));

        ticket.FirstRespondedAt.Should().Be(Now.AddHours(1), "solo la primera respuesta cuenta");
        ticket.Status.Should().Be(TicketStatus.Open);
        ticket.Comments.Should().HaveCount(2);
        ticket.DomainEvents.OfType<TicketStatusChanged>().Should().ContainSingle()
            .Which.Should().Match<TicketStatusChanged>(e => e.From == TicketStatus.New && e.To == TicketStatus.Open);
    }

    [Fact]
    public void PrimeraRespuestaTardia_MarcaElIncumplimiento()
    {
        var ticket = Nuevo();

        ticket.AddComment(Agente, authorIsAgent: true, "Tarde", isInternal: false, Now.AddHours(9));

        ticket.Sla.FirstResponseBreachedAt.Should().Be(Now.AddHours(9));
    }

    [Fact]
    public void ComentarioDelSolicitante_NoCuentaComoPrimeraRespuesta()
    {
        var ticket = Nuevo();

        ticket.AddComment(Cliente, authorIsAgent: false, "Más datos", isInternal: false, Now.AddHours(1));

        ticket.FirstRespondedAt.Should().BeNull();
        ticket.Status.Should().Be(TicketStatus.New);
    }

    [Theory]
    [InlineData(TicketStatus.Pending)]
    [InlineData(TicketStatus.Resolved)]
    public void RespuestaDelSolicitante_ReabreElTicket(TicketStatus estado)
    {
        var ticket = TicketWorkflowTests.TicketEn(estado);
        var cliente = ticket.RequesterId;

        ticket.AddComment(cliente, authorIsAgent: false, "Sigue fallando", isInternal: false, Now.AddHours(3));

        ticket.Status.Should().Be(TicketStatus.Open);
        ticket.ResolvedAt.Should().BeNull();
        ticket.Sla.IsPaused.Should().BeFalse();
    }

    [Fact]
    public void NotaInterna_NoTieneEfectosSobreElTicket()
    {
        var ticket = Nuevo();
        ticket.ClearDomainEvents();

        var nota = ticket.AddComment(Agente, authorIsAgent: true, "Revisar logs", isInternal: true, Now.AddHours(1));

        nota.IsInternal.Should().BeTrue();
        ticket.FirstRespondedAt.Should().BeNull();
        ticket.Status.Should().Be(TicketStatus.New);
        ticket.DomainEvents.Should().ContainSingle().Which.Should().BeOfType<TicketCommentAdded>()
            .Which.IsInternal.Should().BeTrue();
    }

    [Fact]
    public void Cliente_NoPuedeEscribirNotasInternas() =>
        FluentActions.Invoking(() => Nuevo().AddComment(Cliente, authorIsAgent: false, "x", isInternal: true, Now))
            .Should().Throw<DomainException>().WithMessage("Solo los agentes pueden escribir notas internas.");

    [Fact]
    public void Asignar_UnTicketNuevo_LoAbre()
    {
        var ticket = Nuevo();
        ticket.ClearDomainEvents();

        ticket.Assign(Agente, Agente, automatic: false, Now.AddMinutes(5));

        ticket.AssigneeId.Should().Be(Agente);
        ticket.Status.Should().Be(TicketStatus.Open);
        ticket.DomainEvents.Select(e => e.GetType()).Should().Equal(typeof(TicketAssigned), typeof(TicketStatusChanged));
    }

    [Fact]
    public void Reasignar_Desasignar_YNoOp()
    {
        var ticket = Nuevo();
        var otro = Guid.NewGuid();
        ticket.Assign(Agente, Agente, automatic: true, Now);
        ticket.ClearDomainEvents();

        ticket.Assign(otro, Agente, automatic: false, Now.AddMinutes(1));
        ticket.Assign(otro, Agente, automatic: false, Now.AddMinutes(2));
        ticket.Assign(null, Agente, automatic: false, Now.AddMinutes(3));

        ticket.AssigneeId.Should().BeNull();
        ticket.Status.Should().Be(TicketStatus.Open, "desasignar no cambia el estado");
        ticket.DomainEvents.OfType<TicketAssigned>().Select(e => (e.From, e.To))
            .Should().Equal((Agente, otro), (otro, (Guid?)null));
    }

    [Fact]
    public void Tags_SeNormalizanSinDuplicados()
    {
        var ticket = Nuevo();

        ticket.ReplaceTags([" VIP ", "facturación", "vip", "error-500", "nivel_2"], Agente, Now);

        ticket.Tags.Should().Equal("vip", "facturación", "error-500", "nivel_2");
        ticket.DomainEvents.OfType<TicketTagsChanged>().Should().ContainSingle();
    }

    [Fact]
    public void Tags_IgualesALosActuales_NoGeneranEvento()
    {
        var ticket = Nuevo();
        ticket.ReplaceTags(["vip"], Agente, Now);
        ticket.ClearDomainEvents();

        ticket.ReplaceTags(["VIP"], Agente, Now);

        ticket.DomainEvents.Should().BeEmpty();
    }

    [Theory]
    [InlineData("con espacio", "solo puede tener letras")]
    [InlineData("acción!", "solo puede tener letras")]
    [InlineData("", "no pueden estar vacíos")]
    [InlineData("abcdefghijklmnopqrstuvwxyz012345", "como máximo 30 caracteres")]
    public void Tags_Invalidos_Lanzan(string tag, string mensaje) =>
        FluentActions.Invoking(() => Nuevo().ReplaceTags([tag], Agente, Now))
            .Should().Throw<DomainException>().WithMessage($"*{mensaje}*");

    [Fact]
    public void Tags_MasDeDiez_Lanza() =>
        FluentActions.Invoking(() => Nuevo().ReplaceTags(Enumerable.Range(1, 11).Select(i => $"t{i}"), Agente, Now))
            .Should().Throw<DomainException>().WithMessage("Un ticket puede tener como máximo 10 tags.");

    [Fact]
    public void Adjunto_DeUnaNotaInterna_EsInterno()
    {
        var ticket = Nuevo();
        var nota = ticket.AddComment(Agente, authorIsAgent: true, "Captura", isInternal: true, Now);
        ticket.ClearDomainEvents();

        ticket.AddAttachment(nota.Id, "log.txt", "text/plain", 10, "clave", Agente, Now);

        ticket.DomainEvents.Should().ContainSingle().Which.Should().BeOfType<TicketAttachmentAdded>()
            .Which.IsInternal.Should().BeTrue();
    }

    [Fact]
    public void Adjunto_DeUnComentarioAjeno_Lanza() =>
        FluentActions.Invoking(() => Nuevo().AddAttachment(Guid.NewGuid(), "a.pdf", "application/pdf", 1, "k", Agente, Now))
            .Should().Throw<DomainException>().WithMessage("El comentario indicado no existe en este ticket.");

    private static Ticket Nuevo() =>
        Ticket.Create("Asunto", "Descripción", Cliente, teamId: null, SlaPolicy.CreateDefault(), Cliente, Now);
}
