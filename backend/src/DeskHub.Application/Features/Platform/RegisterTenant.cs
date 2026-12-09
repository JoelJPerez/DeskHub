using DeskHub.Application.Abstractions;
using DeskHub.Application.Common;
using DeskHub.Domain.Catalog;
using DeskHub.Domain.Users;
using FluentValidation;
using Mediator;
using Microsoft.EntityFrameworkCore;

namespace DeskHub.Application.Features.Platform;

/// <summary>Registra un helpdesk nuevo. El schema se aprovisiona en segundo plano.</summary>
public sealed record RegisterTenantCommand(
    string CompanyName,
    string Slug,
    string OwnerName,
    string OwnerEmail,
    string OwnerPassword,
    string PlanCode) : ICommand<TenantStatusDto>;

public sealed class RegisterTenantValidator : AbstractValidator<RegisterTenantCommand>
{
    public RegisterTenantValidator()
    {
        RuleFor(x => x.CompanyName)
            .NotEmpty().WithMessage("El nombre de la empresa es obligatorio.")
            .MaximumLength(Tenant.NameMaxLength).WithMessage($"El nombre de la empresa no puede superar {Tenant.NameMaxLength} caracteres.");

        RuleFor(x => x.Slug)
            .NotEmpty().WithMessage("El identificador es obligatorio.")
            .Custom((slug, context) =>
            {
                if (!string.IsNullOrWhiteSpace(slug) && TenantSlug.Validate(TenantSlug.Normalize(slug)) is { } error)
                {
                    context.AddFailure(error);
                }
            });

        RuleFor(x => x.OwnerName).PersonName();
        RuleFor(x => x.OwnerEmail).ValidEmail();
        RuleFor(x => x.OwnerPassword).StrongPassword();

        RuleFor(x => x.PlanCode)
            .Must(code => Plan.Find(code) is not null)
            .WithMessage("El plan no existe. Opciones: free, pro o enterprise.");
    }
}

public sealed class RegisterTenantHandler(
    ICatalogDbContext catalog,
    ITenantStore tenantStore,
    IPasswordHasher passwordHasher,
    ITenantProvisioningScheduler scheduler,
    TimeProvider clock) : ICommandHandler<RegisterTenantCommand, TenantStatusDto>
{
    public async ValueTask<TenantStatusDto> Handle(RegisterTenantCommand command, CancellationToken cancellationToken)
    {
        var slug = TenantSlug.Normalize(command.Slug);

        if (await catalog.Tenants.AnyAsync(t => t.Slug == slug, cancellationToken))
        {
            throw new ConflictException($"El identificador '{slug}' ya está en uso.");
        }

        var now = clock.GetUtcNow();
        var owner = new PendingOwner(
            command.OwnerName.Trim(),
            User.NormalizeEmail(command.OwnerEmail),
            passwordHasher.Hash(command.OwnerPassword));

        var tenant = Tenant.Register(command.CompanyName, slug, command.PlanCode, owner, now);
        catalog.Tenants.Add(tenant);
        catalog.Subscriptions.Add(Subscription.Start(tenant.Id, tenant.PlanCode, now));

        try
        {
            await catalog.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateException ex)
        {
            // Dos registros simultáneos con el mismo slug: el índice único decide.
            throw new ConflictException($"El identificador '{slug}' ya está en uso.", ex);
        }

        // La caché pudo guardar "no existe" para este slug (por ejemplo, un login anterior al registro).
        await tenantStore.InvalidateAsync(slug, cancellationToken);
        await scheduler.EnqueueAsync(tenant.Id, cancellationToken);

        return TenantStatusDto.From(tenant);
    }
}
