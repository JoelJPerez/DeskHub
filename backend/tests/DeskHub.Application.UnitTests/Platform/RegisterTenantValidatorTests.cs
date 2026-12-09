using DeskHub.Application.Features.Auth;
using DeskHub.Application.Features.Platform;

namespace DeskHub.Application.UnitTests.Platform;

public sealed class RegisterTenantValidatorTests
{
    private readonly RegisterTenantValidator _validator = new();

    private static RegisterTenantCommand Valido() =>
        new("Acme Corp", "acme", "Ana Owner", "ana@acme.test", "Acme12345", "pro");

    [Fact]
    public void ComandoValido_NoTieneErrores() =>
        _validator.Validate(Valido()).IsValid.Should().BeTrue();

    [Theory]
    [InlineData("corta1", "al menos 8 caracteres")]
    [InlineData("soloLetras", "combinar letras y números")]
    [InlineData("12345678", "combinar letras y números")]
    public void ContrasenaDebil_EsRechazadaEnEspanol(string password, string mensaje)
    {
        var result = _validator.Validate(Valido() with { OwnerPassword = password });

        result.Errors.Should().Contain(e => e.PropertyName == nameof(RegisterTenantCommand.OwnerPassword) && e.ErrorMessage.Contains(mensaje));
    }

    [Fact]
    public void SlugReservado_EsRechazado() =>
        _validator.Validate(Valido() with { Slug = "admin" }).Errors
            .Should().ContainSingle(e => e.PropertyName == nameof(RegisterTenantCommand.Slug) && e.ErrorMessage.Contains("reservado"));

    [Fact]
    public void SlugConMayusculas_SeNormalizaYEsValido() =>
        _validator.Validate(Valido() with { Slug = " ACME " }).IsValid.Should().BeTrue();

    [Fact]
    public void CorreoInvalido_EsRechazado() =>
        _validator.Validate(Valido() with { OwnerEmail = "no-es-correo" }).Errors
            .Should().ContainSingle(e => e.ErrorMessage == "El correo no tiene un formato válido.");

    [Fact]
    public void PlanInexistente_EsRechazado() =>
        _validator.Validate(Valido() with { PlanCode = "gold" }).Errors
            .Should().ContainSingle(e => e.PropertyName == nameof(RegisterTenantCommand.PlanCode));

    [Fact]
    public void Login_SinDatos_PideCorreoYContrasena()
    {
        var result = new LoginValidator().Validate(new LoginCommand("", ""));

        result.Errors.Select(e => e.ErrorMessage).Should().BeEquivalentTo("El correo es obligatorio.", "La contraseña es obligatoria.");
    }
}
