using DeskHub.Application.Abstractions;
using DeskHub.Application.Common;
using DeskHub.Domain.Users;
using FluentValidation;
using Mediator;
using Microsoft.EntityFrameworkCore;

namespace DeskHub.Application.Features.Auth;

/// <summary>Inicia sesión en el tenant del request.</summary>
public sealed record LoginCommand(string Email, string Password) : ICommand<AuthResult>;

public sealed class LoginValidator : AbstractValidator<LoginCommand>
{
    public LoginValidator()
    {
        RuleFor(x => x.Email).NotEmpty().WithMessage("El correo es obligatorio.");
        RuleFor(x => x.Password).NotEmpty().WithMessage("La contraseña es obligatoria.");
    }
}

public sealed class LoginHandler(
    ITenantDbContext db,
    ITenantContext tenantContext,
    IPasswordHasher passwordHasher,
    ITokenService tokens,
    TimeProvider clock) : ICommandHandler<LoginCommand, AuthResult>
{
    internal const string InvalidCredentials = "Correo o contraseña incorrectos.";

    public async ValueTask<AuthResult> Handle(LoginCommand command, CancellationToken cancellationToken)
    {
        var email = User.NormalizeEmail(command.Email);
        var user = await db.Users.FirstOrDefaultAsync(u => u.Email == email, cancellationToken);

        // Mismo mensaje para usuario inexistente, inactivo o contraseña errada: no se revela qué falló.
        if (user is null || !user.IsActive || !passwordHasher.Verify(user.PasswordHash, command.Password))
        {
            throw new UnauthorizedException(InvalidCredentials);
        }

        var now = clock.GetUtcNow();
        user.RecordLogin(now);

        var refresh = tokens.CreateRefreshToken(now);
        db.RefreshTokens.Add(RefreshToken.Issue(user.Id, refresh.Hash, familyId: Guid.NewGuid(), now, tokens.RefreshTokenLifetime));
        await db.SaveChangesAsync(cancellationToken);

        return new AuthResult(tokens.CreateAccessToken(user, tenantContext.Tenant), refresh, UserSummaryDto.From(user));
    }
}
