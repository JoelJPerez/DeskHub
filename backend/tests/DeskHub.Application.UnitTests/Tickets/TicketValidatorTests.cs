using DeskHub.Application.Features.Tickets;
using DeskHub.Domain.Sla;
using DeskHub.Domain.Tickets;

namespace DeskHub.Application.UnitTests.Tickets;

public sealed class TicketValidatorTests
{
    [Fact]
    public void Crear_Valido() =>
        new CreateTicketValidator().Validate(new CreateTicketCommand("Asunto", "Descripción")).IsValid.Should().BeTrue();

    [Fact]
    public void Crear_Invalido_MensajesEnEspanol()
    {
        var result = new CreateTicketValidator().Validate(new CreateTicketCommand(
            "", new string('x', Ticket.DescriptionMaxLength + 1), Priority: (TicketPriority)9, Tags: [.. Enumerable.Range(0, 11).Select(i => $"t{i}")]));

        result.Errors.Select(e => e.ErrorMessage).Should().BeEquivalentTo(
            "El asunto es obligatorio.",
            "La descripción no puede superar 10000 caracteres.",
            "La prioridad no es válida.",
            "Un ticket puede tener como máximo 10 tags.");
    }

    [Fact]
    public void Editar_SinCampos_EsInvalido() =>
        new UpdateTicketValidator().Validate(new UpdateTicketCommand(Guid.NewGuid(), null, null, null))
            .Errors.Should().ContainSingle().Which.ErrorMessage.Should().StartWith("Indique al menos un campo");

    [Fact]
    public void Estado_FueraDelEnum_EsInvalido() =>
        new ChangeTicketStatusValidator().Validate(new ChangeTicketStatusCommand(Guid.NewGuid(), (TicketStatus)42))
            .Errors.Should().ContainSingle().Which.ErrorMessage.Should().Be("El estado no es válido.");

    [Theory]
    [InlineData(null, true)]
    [InlineData("number", true)]
    [InlineData("-updatedAt", true)]
    [InlineData("priority", true)]
    [InlineData("-status", true)]
    [InlineData("subject", false)]
    [InlineData("--number", false)]
    [InlineData("number-", false)]
    [InlineData("Number", false)]
    public void Orden_ListaBlanca(string? sort, bool valid) => TicketSort.IsValid(sort).Should().Be(valid);

    [Fact]
    public void Listado_PaginaYFiltros()
    {
        var query = new ListTicketsQuery(
            new TicketFilter(Sla: (SlaStatus)9, Q: new string('q', TicketFilter.QMaxLength + 1), Tags: [""]),
            Sort: "subject",
            Page: 0,
            PageSize: 101);

        new ListTicketsValidator().Validate(query).Errors.Select(e => e.ErrorMessage).Should().BeEquivalentTo(
            "El estado de SLA no es válido.",
            "La búsqueda no puede superar 200 caracteres.",
            "Los tags no pueden estar vacíos.",
            TicketSort.Describe(),
            "La página debe ser 1 o mayor.",
            "El tamaño de página debe estar entre 1 y 100.");
    }
}
