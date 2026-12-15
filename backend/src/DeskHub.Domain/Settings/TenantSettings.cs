using DeskHub.Domain.Common;

namespace DeskHub.Domain.Settings;

/// <summary>Ajustes del tenant (fila única en su schema).</summary>
public sealed class TenantSettings : Entity
{
    public const int DefaultAutoCloseDays = 3;
    public const string DefaultTimeZone = "America/Bogota";

    private TenantSettings()
    {
    }

    public string DisplayName { get; private set; } = null!;

    public bool AllowCustomerSignup { get; private set; }

    public Guid? DefaultTeamId { get; private set; }

    public int AutoCloseResolvedAfterDays { get; private set; }

    /// <summary>Zona horaria IANA para mostrar fechas.</summary>
    public string TimeZone { get; private set; } = null!;

    public const int DisplayNameMaxLength = 100;
    public const int TimeZoneMaxLength = 64;
    public const int MaxAutoCloseDays = 90;

    public void Update(string displayName, bool allowCustomerSignup, Guid? defaultTeamId, int autoCloseResolvedAfterDays, string timeZone)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(displayName);
        ArgumentException.ThrowIfNullOrWhiteSpace(timeZone);
        DisplayName = displayName.Trim();
        AllowCustomerSignup = allowCustomerSignup;
        DefaultTeamId = defaultTeamId;
        AutoCloseResolvedAfterDays = autoCloseResolvedAfterDays;
        TimeZone = timeZone.Trim();
    }

    public static TenantSettings CreateDefault(string displayName, Guid defaultTeamId) =>
        new()
        {
            DisplayName = displayName,
            AllowCustomerSignup = true,
            DefaultTeamId = defaultTeamId,
            AutoCloseResolvedAfterDays = DefaultAutoCloseDays,
            TimeZone = DefaultTimeZone,
        };
}
