namespace DeskHub.Domain.Catalog;

[Flags]
public enum PlanFeatures
{
    None = 0,
    CustomSlaPolicies = 1,
    RoundRobinAssignment = 2,
    SharedViews = 4,
}

/// <summary>Plan de suscripción. Los planes son datos semilla del catálogo.</summary>
public sealed class Plan
{
    public const string Free = "free";
    public const string Pro = "pro";
    public const string Enterprise = "enterprise";

    public static readonly IReadOnlyList<Plan> All =
    [
        new(Free, "Free", 0m, maxAgents: 2, maxTicketsPerMonth: 100, PlanFeatures.None),
        new(Pro, "Pro", 49m, maxAgents: 10, maxTicketsPerMonth: 2000,
            PlanFeatures.CustomSlaPolicies | PlanFeatures.RoundRobinAssignment | PlanFeatures.SharedViews),
        new(Enterprise, "Enterprise", 199m, maxAgents: null, maxTicketsPerMonth: null,
            PlanFeatures.CustomSlaPolicies | PlanFeatures.RoundRobinAssignment | PlanFeatures.SharedViews),
    ];

    private Plan()
    {
    }

    private Plan(string code, string name, decimal monthlyPriceUsd, int? maxAgents, int? maxTicketsPerMonth, PlanFeatures features)
    {
        Code = code;
        Name = name;
        MonthlyPriceUsd = monthlyPriceUsd;
        MaxAgents = maxAgents;
        MaxTicketsPerMonth = maxTicketsPerMonth;
        Features = features;
    }

    public string Code { get; private set; } = null!;

    public string Name { get; private set; } = null!;

    public decimal MonthlyPriceUsd { get; private set; }

    /// <summary>Usuarios activos con rol Owner, Admin o Agent. Null: ilimitado.</summary>
    public int? MaxAgents { get; private set; }

    /// <summary>Tickets creados por mes calendario (UTC). Null: ilimitado.</summary>
    public int? MaxTicketsPerMonth { get; private set; }

    public PlanFeatures Features { get; private set; }

    public bool Includes(PlanFeatures feature) => (Features & feature) == feature;

    public static Plan? Find(string? code) =>
        All.FirstOrDefault(p => string.Equals(p.Code, code, StringComparison.Ordinal));
}
