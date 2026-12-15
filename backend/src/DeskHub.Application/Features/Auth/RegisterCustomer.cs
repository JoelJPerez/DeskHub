using DeskHub.Application.Abstractions;
using DeskHub.Application.Common;
using DeskHub.Domain.Users;
using FluentValidation;
using Mediator;
using Microsoft.EntityFrameworkCore;

namespace DeskHub.Application.Features.Auth;

/// <summary>Autoregistro de un cliente en el helpdesk del request (si los ajustes lo permiten).</summary>
public sealed record RegisterCustomerCommand(string FullName, string Email, string Password) : ICommand<AuthResult>;

public sealed class RegisterCustomerValidator : AbstractValidator<RegisterCustomerCommand>
{
    public RegisterCustomerValidator()
    {
        RuleFor(x => x.FullName).PersonName();
        RuleFor(x => x.Email).ValidEmail();
        RuleFor(x => x.Password).StrongPassword();
    }
}

public sealed class RegisterCustomerHandler(
    ITenantDbContext db,
    IPasswordHasher passwordHasher,
    SessionIssuer sessions,
    TimeProvider clock) : ICommandHandler<RegisterCustomerCommand, AuthResult>
{
    internal const string SignupDisabled = "Este helpdesk no admite el registro de clientes. Pida una cuenta al equipo de soporte.";
    internal const string EmailTaken = "Ya existe una cuenta con ese correo.";

    public async ValueTask<AuthResult> Handle(RegisterCustomerCommand command, CancellationToken cancellationToken)
    {
        var settings = await db.Settings.AsNoTracking().SingleAsync(cancellationToken);
        if (!settings.AllowCustomerSignup)
        {
            throw new ForbiddenException(SignupDisabled);
        }

        var email = User.NormalizeEmail(command.Email);
        if (await db.Users.AnyAsync(u => u.Email == email, cancellationToken))
        {
            throw new ConflictException(EmailTaken);
        }

        var now = clock.GetUtcNow();
        var user = User.Create(email, command.FullName, passwordHasher.Hash(command.Password), Role.Customer, now);
        user.RecordLogin(now);
        db.Users.Add(user);

        try
        {
            return await sessions.IssueAsync(user, now, cancellationToken);
        }
        catch (DbUpdateException ex)
        {
            // Dos registros simultáneos con el mismo correo: el índice único decide.
            throw new ConflictException(EmailTaken, ex);
        }
    }
}
