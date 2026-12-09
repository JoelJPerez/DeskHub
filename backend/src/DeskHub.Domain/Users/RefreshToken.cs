using DeskHub.Domain.Common;

namespace DeskHub.Domain.Users;

/// <summary>
/// Refresh token rotativo. Solo se guarda su hash. Todos los tokens de una misma sesión
/// comparten <see cref="FamilyId"/>: si se reutiliza uno ya rotado, se revoca la familia entera.
/// </summary>
public sealed class RefreshToken : Entity
{
    private RefreshToken()
    {
    }

    public Guid UserId { get; private set; }

    public string TokenHash { get; private set; } = null!;

    public Guid FamilyId { get; private set; }

    public DateTimeOffset CreatedAt { get; private set; }

    public DateTimeOffset ExpiresAt { get; private set; }

    public DateTimeOffset? RevokedAt { get; private set; }

    public Guid? ReplacedById { get; private set; }

    public bool IsActive(DateTimeOffset now) => RevokedAt is null && now < ExpiresAt;

    /// <summary>Un token rotado que vuelve a presentarse indica que alguien más lo tiene.</summary>
    public bool WasRotated => ReplacedById is not null;

    public static RefreshToken Issue(Guid userId, string tokenHash, Guid familyId, DateTimeOffset now, TimeSpan lifetime) =>
        new()
        {
            UserId = userId,
            TokenHash = tokenHash,
            FamilyId = familyId,
            CreatedAt = now,
            ExpiresAt = now.Add(lifetime),
        };

    public void Revoke(DateTimeOffset now) => RevokedAt ??= now;

    public void MarkReplacedBy(RefreshToken next, DateTimeOffset now)
    {
        ArgumentNullException.ThrowIfNull(next);
        ReplacedById = next.Id;
        Revoke(now);
    }
}
