using DeskHub.Domain.Catalog;
using Mediator;

namespace DeskHub.Application.Features.Platform;

public sealed record PlanDto(
    string Code,
    string Name,
    decimal MonthlyPriceUsd,
    int? MaxAgents,
    int? MaxTicketsPerMonth,
    IReadOnlyList<string> Features);

/// <summary>Planes disponibles para registrar un helpdesk.</summary>
public sealed record GetPlansQuery : IQuery<IReadOnlyList<PlanDto>>;

public sealed class GetPlansHandler : IQueryHandler<GetPlansQuery, IReadOnlyList<PlanDto>>
{
    public ValueTask<IReadOnlyList<PlanDto>> Handle(GetPlansQuery query, CancellationToken cancellationToken)
    {
        // Los planes son datos semilla inmutables: se sirven desde el dominio sin ir a la base de datos.
        IReadOnlyList<PlanDto> plans = [.. Plan.All.Select(ToDto)];
        return ValueTask.FromResult(plans);
    }

    private static PlanDto ToDto(Plan plan) => new(
        plan.Code,
        plan.Name,
        plan.MonthlyPriceUsd,
        plan.MaxAgents,
        plan.MaxTicketsPerMonth,
        [.. Enum.GetValues<PlanFeatures>().Where(f => f != PlanFeatures.None && plan.Includes(f)).Select(f => f.ToString())]);
}
