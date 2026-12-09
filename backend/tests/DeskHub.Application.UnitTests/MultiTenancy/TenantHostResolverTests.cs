using DeskHub.Infrastructure.MultiTenancy;

namespace DeskHub.Application.UnitTests.MultiTenancy;

public sealed class TenantHostResolverTests
{
    private static readonly string[] BaseDomains = ["localhost", "deskhub.test"];

    [Theory]
    [InlineData("acme.localhost", "acme")]
    [InlineData("acme.localhost:4200", "acme")]
    [InlineData("ACME.LOCALHOST", "acme")]
    [InlineData("andina.deskhub.test", "andina")]
    [InlineData("localhost", null)]
    [InlineData("localhost:5080", null)]
    [InlineData("a.b.localhost", null)]
    [InlineData("acme.otrodominio.com", null)]
    [InlineData(null, null)]
    public void SlugFromHost(string? host, string? esperado) =>
        TenantHostResolver.SlugFromHost(host, BaseDomains).Should().Be(esperado);

    [Fact]
    public void SoloHeader_UsaElHeader() =>
        TenantHostResolver.Resolve("localhost:5080", " Acme ", BaseDomains).Should().Be(new TenantResolution("acme", null));

    [Fact]
    public void SubdominioYHeaderIguales_EsValido() =>
        TenantHostResolver.Resolve("acme.localhost", "acme", BaseDomains).Slug.Should().Be("acme");

    [Fact]
    public void SubdominioYHeaderDistintos_EsError() =>
        TenantHostResolver.Resolve("acme.localhost", "andina", BaseDomains).Error.Should().Contain("distintos");

    [Fact]
    public void SinSubdominioNiHeader_NoResuelve() =>
        TenantHostResolver.Resolve("localhost", null, BaseDomains).Should().Be(TenantResolution.None);

    [Fact]
    public void SlugInvalido_EsError() =>
        TenantHostResolver.Resolve("localhost", "no_valido", BaseDomains).Error.Should().NotBeNull();
}
