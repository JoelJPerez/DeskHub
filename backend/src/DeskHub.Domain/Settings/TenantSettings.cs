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
