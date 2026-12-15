using DeskHub.Domain.Users;

namespace DeskHub.Application.Abstractions;

public interface IPasswordHasher
{
    string Hash(string password);

    bool Verify(string passwordHash, string password);
}

public sealed record AccessToken(string Value, DateTimeOffset ExpiresAt);

public sealed record IssuedRefreshToken(string Value, string Hash, DateTimeOffset ExpiresAt);

public interface ITokenService
{
    TimeSpan RefreshTokenLifetime { get; }

    AccessToken CreateAccessToken(User user, TenantInfo tenant);

    /// <summary>Genera un refresh token aleatorio y su hash (solo el hash se guarda).</summary>
    IssuedRefreshToken CreateRefreshToken(DateTimeOffset now);

    string HashRefreshToken(string refreshToken);
}

/// <summary>Usuario autenticado del scope actual.</summary>
public interface ICurrentUser
{
    bool IsAuthenticated { get; }

    Guid UserId { get; }

    Role Role { get; }

    Guid? TenantId { get; }

    /// <summary>Permiso derivado del rol (matriz <see cref="RolePermissions"/>).</summary>
    bool HasPermission(string permission);
}
