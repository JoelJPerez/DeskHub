using System.Buffers.Text;
using System.ComponentModel.DataAnnotations;
using System.Security.Claims;
using System.Security.Cryptography;
using System.Text;
using DeskHub.Application.Abstractions;
using DeskHub.Domain.Users;
using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.Options;
using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.IdentityModel.Tokens;

namespace DeskHub.Infrastructure.Identity;

/// <summary>Nombres de los claims del JWT.</summary>
public static class DeskHubClaims
{
    public const string Subject = JwtRegisteredClaimNames.Sub;
    public const string TenantId = "tid";
    public const string Role = "role";
    public const string Email = JwtRegisteredClaimNames.Email;
    public const string Name = JwtRegisteredClaimNames.Name;
}

public sealed class JwtOptions
{
    public const string Section = "Jwt";
    public const int MinSigningKeyBytes = 32;

    [Required(ErrorMessage = "Falta Jwt:Issuer.")]
    public string Issuer { get; set; } = string.Empty;

    [Required(ErrorMessage = "Falta Jwt:Audience.")]
    public string Audience { get; set; } = string.Empty;

    [Required(ErrorMessage = "Falta Jwt:SigningKey.")]
    public string SigningKey { get; set; } = string.Empty;

    [Range(1, 120)]
    public int AccessTokenMinutes { get; set; } = 15;

    [Range(1, 90)]
    public int RefreshTokenDays { get; set; } = 7;

    public bool HasStrongKey => Encoding.UTF8.GetByteCount(SigningKey) >= MinSigningKeyBytes;

    public SymmetricSecurityKey CreateSigningKey() => new(Encoding.UTF8.GetBytes(SigningKey));
}

/// <summary>Emite access tokens (JWT de 15 minutos) y refresh tokens aleatorios.</summary>
public sealed class JwtTokenService(IOptions<JwtOptions> options, TimeProvider clock) : ITokenService
{
    private readonly JsonWebTokenHandler _handler = new();

    public TimeSpan RefreshTokenLifetime => TimeSpan.FromDays(options.Value.RefreshTokenDays);

    public AccessToken CreateAccessToken(User user, TenantInfo tenant)
    {
        ArgumentNullException.ThrowIfNull(user);
        ArgumentNullException.ThrowIfNull(tenant);

        var jwt = options.Value;
        var now = clock.GetUtcNow();
        var expires = now.AddMinutes(jwt.AccessTokenMinutes);

        var descriptor = new SecurityTokenDescriptor
        {
            Issuer = jwt.Issuer,
            Audience = jwt.Audience,
            IssuedAt = now.UtcDateTime,
            NotBefore = now.UtcDateTime,
            Expires = expires.UtcDateTime,
            SigningCredentials = new SigningCredentials(jwt.CreateSigningKey(), SecurityAlgorithms.HmacSha256),
            Subject = new ClaimsIdentity(
            [
                new Claim(DeskHubClaims.Subject, user.Id.ToString()),
                new Claim(DeskHubClaims.TenantId, tenant.Id.ToString()),
                new Claim(DeskHubClaims.Role, user.Role.ToString()),
                new Claim(DeskHubClaims.Email, user.Email),
                new Claim(DeskHubClaims.Name, user.FullName),
                new Claim(JwtRegisteredClaimNames.Jti, Guid.NewGuid().ToString("N")),
            ]),
        };

        return new AccessToken(_handler.CreateToken(descriptor), expires);
    }

    public IssuedRefreshToken CreateRefreshToken(DateTimeOffset now)
    {
        var value = Base64Url.EncodeToString(RandomNumberGenerator.GetBytes(32));
        return new IssuedRefreshToken(value, HashRefreshToken(value), now.Add(RefreshTokenLifetime));
    }

    public string HashRefreshToken(string refreshToken)
    {
        ArgumentNullException.ThrowIfNull(refreshToken);
        return Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(refreshToken)));
    }
}

/// <summary>Hash de contraseñas con el algoritmo de ASP.NET Core Identity (PBKDF2).</summary>
public sealed class IdentityPasswordHasher : IPasswordHasher
{
    private readonly PasswordHasher<User> _hasher = new();

    public string Hash(string password) => _hasher.HashPassword(null!, password);

    public bool Verify(string passwordHash, string password) =>
        _hasher.VerifyHashedPassword(null!, passwordHash, password) != PasswordVerificationResult.Failed;
}
