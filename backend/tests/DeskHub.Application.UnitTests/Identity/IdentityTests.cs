using DeskHub.Application.Abstractions;
using DeskHub.Domain.Catalog;
using DeskHub.Domain.Users;
using DeskHub.Infrastructure.Identity;
using Microsoft.Extensions.Options;
using Microsoft.IdentityModel.JsonWebTokens;

namespace DeskHub.Application.UnitTests.Identity;

public sealed class IdentityTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 9, 15, 0, 0, TimeSpan.Zero);

    [Fact]
    public void PasswordHasher_VerificaSoloLaContrasenaCorrecta()
    {
        var hasher = new IdentityPasswordHasher();
        var hash = hasher.Hash("Acme12345");

        hash.Should().NotContain("Acme12345");
        hasher.Verify(hash, "Acme12345").Should().BeTrue();
        hasher.Verify(hash, "acme12345").Should().BeFalse();
    }

    [Fact]
    public void AccessToken_LlevaSujetoTenantYRol()
    {
        var service = new JwtTokenService(Options.Create(new JwtOptions
        {
            Issuer = "deskhub-api",
            Audience = "deskhub-web",
            SigningKey = "clave-de-prueba-de-al-menos-32-bytes-0123",
            AccessTokenMinutes = 15,
        }), TimeProvider.System);
        var user = User.Create("ana@acme.test", "Ana", "hash", Role.Admin, Now);
        var tenant = new TenantInfo(Guid.NewGuid(), "acme", "Acme", "tenant_acme", "tenant_acme_user", 1, TenantStatus.Active, Plan.Pro, null);

        var token = service.CreateAccessToken(user, tenant);
        var jwt = new JsonWebToken(token.Value);

        jwt.GetClaim(DeskHubClaims.TenantId).Value.Should().Be(tenant.Id.ToString());
        jwt.GetClaim(DeskHubClaims.Role).Value.Should().Be("Admin");
        jwt.GetClaim(DeskHubClaims.Email).Value.Should().Be("ana@acme.test");
        jwt.Audiences.Should().ContainSingle("deskhub-web");
        token.ExpiresAt.Should().BeCloseTo(DateTimeOffset.UtcNow.AddMinutes(15), TimeSpan.FromMinutes(1));
    }

    [Fact]
    public void RefreshToken_SoloSeGuardaSuHash()
    {
        var service = new JwtTokenService(Options.Create(new JwtOptions { RefreshTokenDays = 7 }), TimeProvider.System);

        var refresh = service.CreateRefreshToken(Now);

        refresh.Hash.Should().Be(service.HashRefreshToken(refresh.Value)).And.HaveLength(64).And.NotBe(refresh.Value);
        refresh.ExpiresAt.Should().Be(Now.AddDays(7));
        service.CreateRefreshToken(Now).Value.Should().NotBe(refresh.Value);
    }
}
