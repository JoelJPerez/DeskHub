using DeskHub.Domain.Common;
using DeskHub.Domain.Tickets;

namespace DeskHub.Domain.Sla;

/// <summary>Objetivos de primera respuesta y resolución para una prioridad.</summary>
public sealed record SlaTarget(TicketPriority Priority, int FirstResponseMinutes, int ResolutionMinutes);

/// <summary>Política de SLA: un objetivo por prioridad. Cada tenant tiene una por defecto.</summary>
public sealed class SlaPolicy : Entity
{
    public const int NameMaxLength = 100;
    public const int DefaultAtRiskThresholdPercent = 80;
    public const string DefaultName = "SLA estándar";

    private readonly List<SlaTarget> _targets = [];

    private SlaPolicy()
    {
    }

    public string Name { get; private set; } = null!;

    public bool IsDefault { get; private set; }

    /// <summary>Porcentaje del tiempo consumido a partir del cual el ticket está "en riesgo".</summary>
    public int AtRiskThresholdPercent { get; private set; }

    public IReadOnlyList<SlaTarget> Targets => _targets;

    /// <summary>Política que se crea al aprovisionar un tenant (calendario 24/7).</summary>
    public static SlaPolicy CreateDefault()
    {
        var policy = new SlaPolicy
        {
            Name = DefaultName,
            IsDefault = true,
            AtRiskThresholdPercent = DefaultAtRiskThresholdPercent,
        };

        policy._targets.AddRange(
        [
            new SlaTarget(TicketPriority.Urgent, FirstResponseMinutes: 60, ResolutionMinutes: 4 * 60),
            new SlaTarget(TicketPriority.High, FirstResponseMinutes: 4 * 60, ResolutionMinutes: 24 * 60),
            new SlaTarget(TicketPriority.Normal, FirstResponseMinutes: 8 * 60, ResolutionMinutes: 48 * 60),
            new SlaTarget(TicketPriority.Low, FirstResponseMinutes: 24 * 60, ResolutionMinutes: 120 * 60),
        ]);

        return policy;
    }

    public SlaTarget TargetFor(TicketPriority priority) =>
        _targets.Find(t => t.Priority == priority)
        ?? throw new DomainException($"La política '{Name}' no define objetivos para la prioridad {priority}.");
}

/// <summary>Estado del SLA de un ticket. Se guarda dentro de la tabla de tickets (tipo complejo).</summary>
public sealed class SlaTracking
{
    public Guid? SlaPolicyId { get; private set; }

    public DateTimeOffset? FirstResponseDueAt { get; private set; }

    public DateTimeOffset? ResolutionDueAt { get; private set; }

    public DateTimeOffset? PausedAt { get; private set; }

    public TimeSpan PausedDuration { get; private set; }

    public DateTimeOffset? AtRiskNotifiedAt { get; private set; }

    public DateTimeOffset? FirstResponseBreachedAt { get; private set; }

    public DateTimeOffset? ResolutionBreachedAt { get; private set; }

    /// <summary>Instante en que la primera respuesta pasa a estar "en riesgo" (umbral de la política).</summary>
    public DateTimeOffset? FirstResponseAtRiskAt { get; private set; }

    /// <summary>Instante en que la resolución pasa a estar "en riesgo"; se corre con las pausas.</summary>
    public DateTimeOffset? ResolutionAtRiskAt { get; private set; }

    public bool IsPaused => PausedAt is not null;

    /// <summary>
    /// Calcula los vencimientos desde la creación del ticket con los objetivos de la política.
    /// La resolución suma el tiempo ya pausado; una pausa en curso se suma al reanudar.
    /// </summary>
    public void Apply(SlaPolicy policy, TicketPriority priority, DateTimeOffset createdAt)
    {
        ArgumentNullException.ThrowIfNull(policy);
        var target = policy.TargetFor(priority);
        var threshold = policy.AtRiskThresholdPercent / 100.0;

        SlaPolicyId = policy.Id;
        FirstResponseDueAt = createdAt.AddMinutes(target.FirstResponseMinutes);
        FirstResponseAtRiskAt = createdAt.AddMinutes(target.FirstResponseMinutes * threshold);
        ResolutionDueAt = createdAt.AddMinutes(target.ResolutionMinutes).Add(PausedDuration);
        ResolutionAtRiskAt = createdAt.AddMinutes(target.ResolutionMinutes * threshold).Add(PausedDuration);
    }

    /// <summary>Detiene el reloj de resolución (En espera o Resuelto). La primera respuesta no se pausa.</summary>
    public void Pause(DateTimeOffset now) => PausedAt ??= now;

    /// <summary>Reanuda el reloj: los vencimientos de resolución se corren lo que duró la pausa.</summary>
    public void Resume(DateTimeOffset now)
    {
        if (PausedAt is not { } pausedAt)
        {
            return;
        }

        var span = now > pausedAt ? now - pausedAt : TimeSpan.Zero;
        PausedDuration += span;
        ResolutionDueAt = ResolutionDueAt?.Add(span);
        ResolutionAtRiskAt = ResolutionAtRiskAt?.Add(span);
        PausedAt = null;
    }

    /// <summary>Marca el incumplimiento de primera respuesta si llegó tarde.</summary>
    public void RecordFirstResponse(DateTimeOffset now)
    {
        if (FirstResponseDueAt is { } due && now > due)
        {
            FirstResponseBreachedAt ??= now;
        }
    }

    /// <summary>
    /// Marca el incumplimiento de resolución si llegó tarde. Si el reloj ya estaba pausado (En espera),
    /// cuenta el instante en que se pausó.
    /// </summary>
    public void RecordResolution(DateTimeOffset now)
    {
        var effective = PausedAt ?? now;
        if (ResolutionDueAt is { } due && effective > due)
        {
            ResolutionBreachedAt ??= now;
        }
    }
}
