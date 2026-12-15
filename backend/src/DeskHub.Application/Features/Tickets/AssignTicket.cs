using DeskHub.Application.Abstractions;
using DeskHub.Application.Common;
using DeskHub.Domain.Catalog;
using DeskHub.Domain.Common;
using DeskHub.Domain.Tickets;
using FluentValidation;
using Mediator;

namespace DeskHub.Application.Features.Tickets;

/// <summary>
/// Asigna a un agente (<c>AssigneeId</c>), desasigna (<c>AssigneeId = null</c>) o pide al round-robin del
/// equipo del ticket el siguiente agente disponible (<c>Auto = true</c>, función de plan).
/// </summary>
public sealed record AssignTicketCommand(Guid Id, Guid? AssigneeId, bool Auto) : ICommand<TicketDetailDto>;

public sealed class AssignTicketValidator : AbstractValidator<AssignTicketCommand>
{
    public AssignTicketValidator() =>
        RuleFor(x => x.AssigneeId).Null().When(x => x.Auto)
            .WithMessage("Indique un agente (assigneeId) o pida la asignación automática (auto), no ambos.");
}

public sealed class AssignTicketHandler(
    ITenantDbContext db,
    TicketAccess access,
    ITenantContext tenant,
    RoundRobinAssigner roundRobin,
    TicketMapper mapper,
    TimeProvider clock) : ICommandHandler<AssignTicketCommand, TicketDetailDto>
{
    public async ValueTask<TicketDetailDto> Handle(AssignTicketCommand command, CancellationToken cancellationToken)
    {
        var ticket = await access.FindAsync(command.Id, cancellationToken);
        if (ticket.IsClosed)
        {
            // Antes de reclamar: un ticket cerrado no debe mover la rotación.
            throw new DomainException(Ticket.ClosedMessage);
        }

        Guid? assignee;
        if (command.Auto)
        {
            PlanGuard.EnsureIncludes(tenant.Tenant, PlanFeatures.RoundRobinAssignment);
            if (ticket.TeamId is not { } teamId)
            {
                throw new DomainException("El ticket no tiene equipo: asígnelo a un equipo antes de usar la asignación automática.");
            }

            // El reclamo se guarda solo, antes de modificar el ticket.
            assignee = await roundRobin.ClaimNextAsync(teamId, cancellationToken)
                ?? throw new DomainException("No hay agentes disponibles en el equipo del ticket.");
        }
        else
        {
            assignee = command.AssigneeId;
            if (assignee is { } agentId)
            {
                await TicketReferences.EnsureAgentAsync(db, agentId, cancellationToken);
            }
        }

        ticket.Assign(assignee, access.UserId, command.Auto, clock.GetUtcNow());
        await db.SaveChangesAsync(cancellationToken);
        return await mapper.LoadDetailAsync(ticket.Id, cancellationToken);
    }
}
