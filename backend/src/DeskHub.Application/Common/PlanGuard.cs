using DeskHub.Application.Abstractions;
using DeskHub.Domain.Catalog;

namespace DeskHub.Application.Common;

/// <summary>403: la función existe, pero el plan del tenant no la incluye.</summary>
public sealed class PlanFeatureUnavailableException : ApplicationErrorException
{
    public PlanFeatureUnavailableException()
        : this(PlanFeatures.None)
    {
    }

    public PlanFeatureUnavailableException(string message)
        : base(message)
    {
    }

    public PlanFeatureUnavailableException(string message, Exception innerException)
        : base(message, innerException)
    {
    }

    public PlanFeatureUnavailableException(PlanFeatures feature)
        : base($"Su plan no incluye {Describe(feature)}. Actualice a Pro o Enterprise para usarla.")
    {
        Feature = feature;
    }

    public PlanFeatures Feature { get; }

    private static string Describe(PlanFeatures feature) => feature switch
    {
        PlanFeatures.RoundRobinAssignment => "la asignación automática (round-robin)",
        PlanFeatures.SharedViews => "las vistas compartidas",
        PlanFeatures.CustomSlaPolicies => "las políticas de SLA personalizadas",
        _ => "esta función",
    };
}

/// <summary>Consulta las funciones del plan del tenant actual.</summary>
public static class PlanGuard
{
    public static bool Includes(TenantInfo tenant, PlanFeatures feature)
    {
        ArgumentNullException.ThrowIfNull(tenant);
        return Plan.Find(tenant.PlanCode)?.Includes(feature) == true;
    }

    public static void EnsureIncludes(TenantInfo tenant, PlanFeatures feature)
    {
        if (!Includes(tenant, feature))
        {
            throw new PlanFeatureUnavailableException(feature);
        }
    }
}
