using DeskHub.Application.Features.Auth;
using DeskHub.Application.Features.Settings;
using DeskHub.Application.Features.Users;
using DeskHub.Domain.Users;

namespace DeskHub.Application.UnitTests.Users;

public sealed class UserValidatorTests
{
    [Fact]
    public void Registro_Valido() =>
        new RegisterCustomerValidator().Validate(new RegisterCustomerCommand("Ana", "ana@x.test", "Cliente123")).IsValid.Should().BeTrue();

    [Fact]
    public void Registro_Invalido_MensajesEnEspanol()
    {
        var result = new RegisterCustomerValidator().Validate(new RegisterCustomerCommand("", "no-es-correo", "solotexto"));

        result.Errors.Select(e => e.ErrorMessage).Should().Contain(
            ["El nombre es obligatorio.", "El correo no tiene un formato válido.", "La contraseña debe combinar letras y números."]);
    }

    [Fact]
    public void Edicion_SinCampos_EsInvalida() =>
        new UpdateUserValidator().Validate(new UpdateUserCommand(Guid.NewGuid(), null, null, null))
            .Errors.Should().ContainSingle().Which.ErrorMessage.Should().Be("Indique al menos un campo para actualizar.");

    [Fact]
    public void Edicion_RolFueraDelEnum_EsInvalida() =>
        new UpdateUserValidator().Validate(new UpdateUserCommand(Guid.NewGuid(), null, (Role)42, null)).IsValid.Should().BeFalse();

    [Theory]
    [InlineData(0, true)]
    [InlineData(101, false)]
    public void Listado_PaginaFuera(int page, bool pageInvalid)
    {
        var result = new ListUsersValidator().Validate(new ListUsersQuery(Page: page, PageSize: pageInvalid ? 10 : 101));

        result.Errors.Should().ContainSingle().Which.ErrorMessage.Should().Be(
            pageInvalid ? "La página debe ser 1 o mayor." : "El tamaño de página debe estar entre 1 y 100.");
    }

    [Theory]
    [InlineData("America/Bogota", true)]
    [InlineData("Europe/Madrid", true)]
    [InlineData("UTC", true)]
    [InlineData("SA Pacific Standard Time", false)]
    [InlineData("Hora/DeMarte", false)]
    [InlineData("", false)]
    public void Ajustes_ZonaHorariaIana(string timeZone, bool valid) =>
        UpdateSettingsValidator.IsIanaTimeZone(timeZone).Should().Be(valid);

    [Fact]
    public void Ajustes_DiasFueraDeRango()
    {
        var result = new UpdateSettingsValidator().Validate(new UpdateSettingsCommand("Acme", true, null, 91, "America/Bogota"));

        result.Errors.Should().ContainSingle().Which.ErrorMessage.Should().Be("Los días para el cierre automático deben estar entre 0 y 90.");
    }
}
