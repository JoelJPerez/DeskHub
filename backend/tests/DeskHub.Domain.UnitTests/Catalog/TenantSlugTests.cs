using DeskHub.Domain.Catalog;

namespace DeskHub.Domain.UnitTests.Catalog;

public sealed class TenantSlugTests
{
    [Theory]
    [InlineData("acme")]
    [InlineData("andina-soporte")]
    [InlineData("abc")]
    [InlineData("a1b2c3")]
    [InlineData("empresa-con-treinta-caracteres")]
    public void Validate_SlugValido_NoDevuelveError(string slug) =>
        TenantSlug.Validate(slug).Should().BeNull();

    [Theory]
    [InlineData("ab", "entre 3 y 30")]
    [InlineData("empresa-con-treinta-y-un-caract", "entre 3 y 30")]
    [InlineData("1acme", "debe empezar con una letra")]
    [InlineData("acme-", "no terminar en guion")]
    [InlineData("ac--me", "guiones simples")]
    [InlineData("ac_me", "solo admite")]
    [InlineData("Acme", "solo admite")]
    [InlineData("acmé", "solo admite")]
    [InlineData("admin", "reservado")]
    [InlineData("www", "reservado")]
    public void Validate_SlugInvalido_DevuelveMotivoEnEspanol(string slug, string fragmento) =>
        TenantSlug.Validate(slug).Should().Contain(fragmento);

    [Fact]
    public void Normalize_QuitaEspaciosYPasaAMinusculas() =>
        TenantSlug.Normalize("  Acme-Corp ").Should().Be("acme-corp");

    [Theory]
    [InlineData("acme", "tenant_acme", "tenant_acme_user")]
    [InlineData("andina-soporte", "tenant_andina_soporte", "tenant_andina_soporte_user")]
    public void NombresDeBaseDeDatos_SeDerivanDelSlug(string slug, string schema, string user)
    {
        TenantSlug.ToSchemaName(slug).Should().Be(schema);
        TenantSlug.ToDbUserName(slug).Should().Be(user);
    }
}
