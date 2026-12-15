using DeskHub.Application.Abstractions;
using DeskHub.Domain.Users;

namespace DeskHub.Application.Features.Auth;

/// <summary>Emite la sesión (access token + refresh token en una familia nueva). La comparten el login y el registro.</summary>
public sealed class SessionIssuer(ITenantDbContext db, ITenantContext tenantContext, ITokenService tokens)
{
    /// <summary>Agrega el refresh token y guarda junto con los cambios pendientes del contexto.</summary>
    public async Task<AuthResult> IssueAsync(User user, DateTimeOffset now, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(user);

        var refresh = tokens.CreateRefreshToken(now);
        db.RefreshTokens.Add(RefreshToken.Issue(user.Id, refresh.Hash, familyId: Guid.NewGuid(), now, tokens.RefreshTokenLifetime));
        await db.SaveChangesAsync(cancellationToken);

        return new AuthResult(tokens.CreateAccessToken(user, tenantContext.Tenant), refresh, UserSummaryDto.From(user));
    }
}
