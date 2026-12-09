using DeskHub.Domain.Common;

namespace DeskHub.Domain.Catalog;

public enum SubscriptionStatus
{
    Active,
    Cancelled,
}

/// <summary>Suscripción simulada de un tenant a un plan, por periodos de un mes calendario.</summary>
public sealed class Subscription : Entity
{
    private Subscription()
    {
    }

    public Guid TenantId { get; private set; }

    public string PlanCode { get; private set; } = null!;

    public SubscriptionStatus Status { get; private set; }

    public DateTimeOffset CurrentPeriodStart { get; private set; }

    public DateTimeOffset CurrentPeriodEnd { get; private set; }

    public DateTimeOffset CreatedAt { get; private set; }

    public static Subscription Start(Guid tenantId, string planCode, DateTimeOffset now)
    {
        var periodStart = new DateTimeOffset(now.Year, now.Month, 1, 0, 0, 0, TimeSpan.Zero);
        return new Subscription
        {
            TenantId = tenantId,
            PlanCode = planCode,
            Status = SubscriptionStatus.Active,
            CurrentPeriodStart = periodStart,
            CurrentPeriodEnd = periodStart.AddMonths(1),
            CreatedAt = now,
        };
    }
}

public enum InvoiceStatus
{
    Paid,
}

/// <summary>Factura simulada (no hay cobro real).</summary>
public sealed class Invoice : Entity
{
    private Invoice()
    {
    }

    public Guid TenantId { get; private set; }

    public string Number { get; private set; } = null!;

    public DateTimeOffset PeriodStart { get; private set; }

    public DateTimeOffset PeriodEnd { get; private set; }

    public string PlanCode { get; private set; } = null!;

    public decimal AmountUsd { get; private set; }

    public InvoiceStatus Status { get; private set; }

    public DateTimeOffset IssuedAt { get; private set; }

    public static Invoice Issue(Guid tenantId, string number, Plan plan, DateTimeOffset periodStart, DateTimeOffset periodEnd, DateTimeOffset now)
    {
        ArgumentNullException.ThrowIfNull(plan);
        return new Invoice
        {
            TenantId = tenantId,
            Number = number,
            PlanCode = plan.Code,
            AmountUsd = plan.MonthlyPriceUsd,
            PeriodStart = periodStart,
            PeriodEnd = periodEnd,
            Status = InvoiceStatus.Paid,
            IssuedAt = now,
        };
    }
}
