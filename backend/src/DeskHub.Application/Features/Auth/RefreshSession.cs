using DeskHub.Application.Abstractions;
using DeskHub.Application.Common;
using DeskHub.Domain.Users;
using Mediator;
using Microsoft.EntityFrameworkCore;

namespace DeskHub.Application.Features.Auth;

/// <summary>Rota el refresh token y emite un access token nuevo.</summary>
public sealed record RefreshSessionCommand(string? RefreshToken) : ICommand<AuthResult>;

public sealed class RefreshSessionHandler(
    ITenantDbContext db,
    ITenantContext tenantContext,
    ITokenService tokens,
    TimeProvider clock) : ICommandHandler<RefreshSessionCommand, AuthResult>
{
    internal const string InvalidSession = "La sesión expiró o no es válida. Inicie sesión de nuevo.";

    public async ValueTask<AuthResult> Handle(RefreshSessionCommand command, CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(command.RefreshToken))
        {
            throw new UnauthorizedException(InvalidSession);
        }

        var hash = tokens.HashRefreshToken(command.RefreshToken);
        var current = await db.RefreshTokens.FirstOrDefaultAsync(t => t.TokenHash == hash, cancellationToken)
            ?? throw new UnauthorizedException(InvalidSession);

        var now = clock.GetUtcNow();

        if (current.WasRotated)
        {
            // Reuso de un token ya rotado: alguien más lo tiene. Se cierra la sesión completa.
            await RevokeFamilyAsync(current.FamilyId, now, cancellationToken);
            throw new UnauthorizedException(InvalidSession);
        }

        if (!current.IsActive(now))
        {
            throw new UnauthorizedException(InvalidSession);
        }

        var user = await db.Users.FirstOrDefaultAsync(u => u.Id == current.UserId, cancellationToken);
        if (user is null || !user.IsActive)
        {
            current.Revoke(now);
            await db.SaveChangesAsync(cancellationToken);
            throw new UnauthorizedException(InvalidSession);
        }

        var refresh = tokens.CreateRefreshToken(now);
        var next = RefreshToken.Issue(user.Id, refresh.Hash, current.FamilyId, now, tokens.RefreshTokenLifetime);
        db.RefreshTokens.Add(next);
        current.MarkReplacedBy(next, now);

        try
        {
            await db.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateConcurrencyException ex)
        {
            throw new UnauthorizedException(InvalidSession, ex);
        }

        return new AuthResult(tokens.CreateAccessToken(user, tenantContext.Tenant), refresh, UserSummaryDto.From(user));
    }

    private async Task RevokeFamilyAsync(Guid familyId, DateTimeOffset now, CancellationToken cancellationToken)
    {
        var family = await db.RefreshTokens
            .Where(t => t.FamilyId == familyId && t.RevokedAt == null)
            .ToListAsync(cancellationToken);

        foreach (var token in family)
        {
            token.Revoke(now);
        }

        await db.SaveChangesAsync(cancellationToken);
    }
}

/// <summary>Cierra la sesión revocando el refresh token actual.</summary>
public sealed record LogoutCommand(string? RefreshToken) : ICommand;

public sealed class LogoutHandler(ITenantDbContext db, ITokenService tokens, TimeProvider clock) : ICommandHandler<LogoutCommand>
{
    public async ValueTask<Unit> Handle(LogoutCommand command, CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(command.RefreshToken))
        {
            return Unit.Value;
        }

        var hash = tokens.HashRefreshToken(command.RefreshToken);
        var token = await db.RefreshTokens.FirstOrDefaultAsync(t => t.TokenHash == hash, cancellationToken);
        if (token is not null)
        {
            token.Revoke(clock.GetUtcNow());
            await db.SaveChangesAsync(cancellationToken);
        }

        return Unit.Value;
    }
}
