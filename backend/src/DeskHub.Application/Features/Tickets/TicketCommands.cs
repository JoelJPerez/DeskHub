using DeskHub.Application.Abstractions;
using DeskHub.Application.Common;
using DeskHub.Domain.Tickets;
using DeskHub.Domain.Users;
using FluentValidation;
using Mediator;
using Microsoft.EntityFrameworkCore;

namespace DeskHub.Application.Features.Tickets;

// ---------- Crear ----------

/// <summary>
/// Crea un ticket. Un cliente solo indica asunto y descripción; solicitante, prioridad, equipo y tags
/// son campos de agente (<c>tickets.update</c>). Sin equipo entra al equipo por defecto.
/// </summary>
public sealed record CreateTicketCommand(
    string Subject,
    string Description,
    Guid? RequesterId = null,
    TicketPriority? Priority = null,
    Guid? TeamId = null,
    IReadOnlyList<string>? Tags = null) : ICommand<TicketDetailDto>;

public sealed class CreateTicketValidator : AbstractValidator<CreateTicketCommand>
{
    public CreateTicketValidator()
    {
        RuleFor(x => x.Subject)
            .NotEmpty().WithMessage("El asunto es obligatorio.")
            .MaximumLength(Ticket.SubjectMaxLength).WithMessage($"El asunto no puede superar {Ticket.SubjectMaxLength} caracteres.");
        RuleFor(x => x.Description)
            .NotEmpty().WithMessage("La descripción es obligatoria.")
            .MaximumLength(Ticket.DescriptionMaxLength).WithMessage($"La descripción no puede superar {Ticket.DescriptionMaxLength} caracteres.");
        RuleFor(x => x.Priority).IsInEnum().WithMessage("La prioridad no es válida.");
        RuleFor(x => x.Tags).Must(t => t is null || t.Count <= Ticket.MaxTags)
            .WithMessage($"Un ticket puede tener como máximo {Ticket.MaxTags} tags.");
    }
}

public sealed class CreateTicketHandler(
    ITenantDbContext db,
    ICurrentUser currentUser,
    RoundRobinAssigner roundRobin,
    TicketMapper mapper,
    TimeProvider clock) : ICommandHandler<CreateTicketCommand, TicketDetailDto>
{
    public async ValueTask<TicketDetailDto> Handle(CreateTicketCommand command, CancellationToken cancellationToken)
    {
        var agentFields = command.RequesterId is not null || command.Priority is not null || command.TeamId is not null || command.Tags is not null;
        if (agentFields && !currentUser.HasPermission(Permissions.Tickets.Update))
        {
            throw new ForbiddenException("Solo los agentes pueden indicar el solicitante, la prioridad, el equipo o los tags.");
        }

        var requesterId = currentUser.UserId;
        if (command.RequesterId is { } requester)
        {
            await TicketReferences.EnsureCustomerAsync(db, requester, cancellationToken);
            requesterId = requester;
        }

        var teamId = command.TeamId;
        if (teamId is { } id)
        {
            await TicketReferences.TeamAsync(db, id, cancellationToken);
        }
        else
        {
            teamId = await db.Settings.Select(s => s.DefaultTeamId).SingleAsync(cancellationToken);
        }

        var policy = await SlaPolicyResolver.ResolveAsync(db, teamId, cancellationToken);
        var now = clock.GetUtcNow();
        var actor = currentUser.UserId;

        // Validar antes de reclamar: un tag inválido no debe mover la rotación.
        var tags = command.Tags is null ? null : Ticket.NormalizeTags(command.Tags);

        // El reclamo se guarda antes de agregar el ticket al contexto.
        var assignee = await roundRobin.TryClaimForTeamAsync(teamId, cancellationToken);

        var ticket = Ticket.Create(command.Subject, command.Description, requesterId, teamId, policy, actor, now);
        if (command.Priority is { } priority)
        {
            ticket.ChangePriority(priority, policy, actor, now);
        }

        if (tags is not null)
        {
            ticket.ReplaceTags(tags, actor, now);
        }

        if (assignee is { } agent)
        {
            ticket.Assign(agent, actorId: null, automatic: true, now);
        }

        db.Tickets.Add(ticket);
        await db.SaveChangesAsync(cancellationToken);
        return await mapper.LoadDetailAsync(ticket.Id, cancellationToken);
    }
}

// ---------- Editar ----------

/// <summary>Cambia prioridad, tags o equipo. Mover a un equipo con asignación automática asigna si no hay asignado.</summary>
public sealed record UpdateTicketCommand(Guid Id, TicketPriority? Priority, IReadOnlyList<string>? Tags, Guid? TeamId) : ICommand<TicketDetailDto>;

public sealed class UpdateTicketValidator : AbstractValidator<UpdateTicketCommand>
{
    public UpdateTicketValidator()
    {
        RuleFor(x => x).Must(x => x.Priority is not null || x.Tags is not null || x.TeamId is not null)
            .WithName("body").WithMessage("Indique al menos un campo para actualizar: priority, tags o teamId.");
        RuleFor(x => x.Priority).IsInEnum().WithMessage("La prioridad no es válida.");
        RuleFor(x => x.Tags).Must(t => t is null || t.Count <= Ticket.MaxTags)
            .WithMessage($"Un ticket puede tener como máximo {Ticket.MaxTags} tags.");
    }
}

public sealed class UpdateTicketHandler(
    ITenantDbContext db,
    TicketAccess access,
    RoundRobinAssigner roundRobin,
    TicketMapper mapper,
    TimeProvider clock) : ICommandHandler<UpdateTicketCommand, TicketDetailDto>
{
    public async ValueTask<TicketDetailDto> Handle(UpdateTicketCommand command, CancellationToken cancellationToken)
    {
        var ticket = await access.FindAsync(command.Id, cancellationToken);
        if (ticket.IsClosed)
        {
            throw new Domain.Common.DomainException(Ticket.ClosedMessage);
        }

        var tags = command.Tags is null ? null : Ticket.NormalizeTags(command.Tags);
        var movesTeam = command.TeamId is { } newTeam && newTeam != ticket.TeamId;
        if (movesTeam)
        {
            await TicketReferences.TeamAsync(db, command.TeamId!.Value, cancellationToken);
        }

        // Reclamo primero (se guarda solo): el ticket todavía no tiene cambios en el contexto.
        Guid? autoAssignee = movesTeam && ticket.AssigneeId is null
            ? await roundRobin.TryClaimForTeamAsync(command.TeamId, cancellationToken)
            : null;

        var now = clock.GetUtcNow();
        var actor = access.UserId;
        var policy = await SlaPolicyResolver.ResolveAsync(db, command.TeamId ?? ticket.TeamId, cancellationToken);

        if (movesTeam)
        {
            ticket.MoveToTeam(command.TeamId, policy, actor, now);
        }

        if (command.Priority is { } priority)
        {
            ticket.ChangePriority(priority, policy, actor, now);
        }

        if (tags is not null)
        {
            ticket.ReplaceTags(tags, actor, now);
        }

        if (autoAssignee is { } agent)
        {
            ticket.Assign(agent, actorId: null, automatic: true, now);
        }

        await db.SaveChangesAsync(cancellationToken);
        return await mapper.LoadDetailAsync(ticket.Id, cancellationToken);
    }
}

// ---------- Estado ----------

public sealed record ChangeTicketStatusCommand(Guid Id, TicketStatus Status) : ICommand<TicketDetailDto>;

public sealed class ChangeTicketStatusValidator : AbstractValidator<ChangeTicketStatusCommand>
{
    public ChangeTicketStatusValidator() =>
        RuleFor(x => x.Status).IsInEnum().WithMessage("El estado no es válido.");
}

public sealed class ChangeTicketStatusHandler(ITenantDbContext db, TicketAccess access, TicketMapper mapper, TimeProvider clock)
    : ICommandHandler<ChangeTicketStatusCommand, TicketDetailDto>
{
    public async ValueTask<TicketDetailDto> Handle(ChangeTicketStatusCommand command, CancellationToken cancellationToken)
    {
        var ticket = await access.FindAsync(command.Id, cancellationToken);
        ticket.ChangeStatus(command.Status, access.UserId, clock.GetUtcNow());
        await db.SaveChangesAsync(cancellationToken);
        return await mapper.LoadDetailAsync(ticket.Id, cancellationToken);
    }
}

// ---------- Consultas ----------

public sealed record GetTicketQuery(Guid Id) : IQuery<TicketDetailDto>;

public sealed class GetTicketHandler(TicketMapper mapper) : IQueryHandler<GetTicketQuery, TicketDetailDto>
{
    public async ValueTask<TicketDetailDto> Handle(GetTicketQuery query, CancellationToken cancellationToken) =>
        await mapper.LoadDetailAsync(query.Id, cancellationToken);
}

/// <summary>Bandeja paginada. Con <c>ViewId</c>, los filtros y el orden de la vista reemplazan a los de la query.</summary>
public sealed record ListTicketsQuery(
    TicketFilter Filter,
    string? Sort = null,
    Guid? ViewId = null,
    int Page = 1,
    int PageSize = Paging.DefaultPageSize) : IQuery<PagedResult<TicketListItemDto>>;

public sealed class ListTicketsValidator : AbstractValidator<ListTicketsQuery>
{
    public ListTicketsValidator()
    {
        RuleFor(x => x.Filter).NotNull().SetValidator(new TicketFilterValidator());
        RuleFor(x => x.Sort).Must(TicketSort.IsValid).WithMessage(TicketSort.Describe());
        RuleFor(x => x.Page).ValidPage();
        RuleFor(x => x.PageSize).ValidPageSize();
    }
}

public sealed class ListTicketsHandler(ITenantDbContext db, TicketAccess access, TicketMapper mapper, Views.SavedViewResolver views, TimeProvider clock)
    : IQueryHandler<ListTicketsQuery, PagedResult<TicketListItemDto>>
{
    public async ValueTask<PagedResult<TicketListItemDto>> Handle(ListTicketsQuery query, CancellationToken cancellationToken)
    {
        var (filter, sort) = (query.Filter, query.Sort);
        if (query.ViewId is { } viewId)
        {
            // La vista reemplaza los filtros y el orden de la query.
            (filter, sort) = await views.ResolveAsync(viewId, cancellationToken);
        }

        var tickets = TicketFilters.Apply(access.Visible(db.Tickets.AsNoTracking()), filter, access.IsAgent, access.UserId, clock.GetUtcNow());
        var page = await TicketSort.Apply(tickets, sort).ToPagedAsync(query.Page, query.PageSize, cancellationToken);
        return new PagedResult<TicketListItemDto>(await mapper.ToListItemsAsync(page.Items, cancellationToken), page.Page, page.PageSize, page.Total);
    }
}
