using DeskHub.Application.Abstractions;
using DeskHub.Domain.Common;
using DeskHub.Domain.Settings;
using FluentValidation;
using Mediator;
using Microsoft.EntityFrameworkCore;

namespace DeskHub.Application.Features.Settings;

public sealed record SettingsDto(string DisplayName, bool AllowCustomerSignup, Guid? DefaultTeamId, int AutoCloseResolvedAfterDays, string TimeZone)
{
    public static SettingsDto From(TenantSettings settings)
    {
        ArgumentNullException.ThrowIfNull(settings);
        return new(settings.DisplayName, settings.AllowCustomerSignup, settings.DefaultTeamId, settings.AutoCloseResolvedAfterDays, settings.TimeZone);
    }
}

/// <summary>Ajustes del helpdesk.</summary>
public sealed record GetSettingsQuery : IQuery<SettingsDto>;

public sealed class GetSettingsHandler(ITenantDbContext db) : IQueryHandler<GetSettingsQuery, SettingsDto>
{
    public async ValueTask<SettingsDto> Handle(GetSettingsQuery query, CancellationToken cancellationToken) =>
        SettingsDto.From(await db.Settings.AsNoTracking().SingleAsync(cancellationToken));
}

/// <summary>Reemplaza los ajustes. <c>AutoCloseResolvedAfterDays = 0</c> desactiva el cierre automático (Sprint 4).</summary>
public sealed record UpdateSettingsCommand(
    string DisplayName,
    bool AllowCustomerSignup,
    Guid? DefaultTeamId,
    int AutoCloseResolvedAfterDays,
    string TimeZone) : ICommand<SettingsDto>;

public sealed class UpdateSettingsValidator : AbstractValidator<UpdateSettingsCommand>
{
    public UpdateSettingsValidator()
    {
        RuleFor(x => x.DisplayName)
            .NotEmpty().WithMessage("El nombre del helpdesk es obligatorio.")
            .MaximumLength(TenantSettings.DisplayNameMaxLength)
            .WithMessage($"El nombre del helpdesk no puede superar {TenantSettings.DisplayNameMaxLength} caracteres.");
        RuleFor(x => x.AutoCloseResolvedAfterDays)
            .InclusiveBetween(0, TenantSettings.MaxAutoCloseDays)
            .WithMessage($"Los días para el cierre automático deben estar entre 0 y {TenantSettings.MaxAutoCloseDays}.");
        RuleFor(x => x.TimeZone)
            .NotEmpty().WithMessage("La zona horaria es obligatoria.")
            .MaximumLength(TenantSettings.TimeZoneMaxLength).WithMessage("La zona horaria no es válida.")
            .Must(IsIanaTimeZone).WithMessage("La zona horaria debe ser un identificador IANA, por ejemplo 'America/Bogota'.");
    }

    /// <summary>Solo identificadores IANA, en Windows y en Linux (los de Windows, como "SA Pacific Standard Time", no).</summary>
    public static bool IsIanaTimeZone(string? timeZone) =>
        timeZone is not null
        && (timeZone == "UTC" || timeZone.Contains('/', StringComparison.Ordinal))
        && TimeZoneInfo.TryConvertIanaIdToWindowsId(timeZone, out _);
}

public sealed class UpdateSettingsHandler(ITenantDbContext db) : ICommandHandler<UpdateSettingsCommand, SettingsDto>
{
    public async ValueTask<SettingsDto> Handle(UpdateSettingsCommand command, CancellationToken cancellationToken)
    {
        if (command.DefaultTeamId is { } teamId && !await db.Teams.AnyAsync(t => t.Id == teamId, cancellationToken))
        {
            throw new DomainException("El equipo por defecto no existe.");
        }

        var settings = await db.Settings.SingleAsync(cancellationToken);
        settings.Update(command.DisplayName, command.AllowCustomerSignup, command.DefaultTeamId, command.AutoCloseResolvedAfterDays, command.TimeZone);
        await db.SaveChangesAsync(cancellationToken);
        return SettingsDto.From(settings);
    }
}
