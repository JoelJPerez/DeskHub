using DeskHub.Application.Abstractions;
using DeskHub.Application.Common;
using DeskHub.Domain.Catalog;
using DeskHub.Domain.Common;
using DeskHub.Domain.Teams;
using DeskHub.Domain.Users;
using FluentValidation;
using Mediator;
using Microsoft.EntityFrameworkCore;

namespace DeskHub.Application.Features.Teams;

public sealed record TeamMemberDto(Guid UserId, string FullName, string Email, bool IsAvailable, bool IsActive, DateTimeOffset? LastAssignedAt);

public sealed record TeamDto(Guid Id, string Name, string? Description, bool AutoAssign, bool IsDefault, IReadOnlyList<TeamMemberDto> Members);

internal static class TeamQueries
{
    public const string NameTaken = "Ya existe un equipo con ese nombre.";
    public const string NotFound = "El equipo no existe.";

    public static async Task<TeamDto> LoadAsync(ITenantDbContext db, Guid teamId, CancellationToken cancellationToken) =>
        (await ListAsync(db, teamId, cancellationToken)).SingleOrDefault() ?? throw new NotFoundException(NotFound);

    public static async Task<List<TeamDto>> ListAsync(ITenantDbContext db, Guid? teamId, CancellationToken cancellationToken)
    {
        var defaultTeamId = await db.Settings.Select(s => s.DefaultTeamId).SingleAsync(cancellationToken);
        var teams = await db.Teams.AsNoTracking()
            .Where(t => teamId == null || t.Id == teamId)
            .OrderBy(t => t.Name)
            .Select(t => new { t.Id, t.Name, t.Description, t.AutoAssign })
            .ToListAsync(cancellationToken);

        var ids = teams.Select(t => t.Id).ToList();
        var members = await (
                from m in db.TeamMembers.AsNoTracking()
                join u in db.Users.AsNoTracking() on m.UserId equals u.Id
                where ids.Contains(m.TeamId)
                orderby u.FullName
                select new { m.TeamId, Dto = new TeamMemberDto(u.Id, u.FullName, u.Email, m.IsAvailable, u.IsActive, m.LastAssignedAt) })
            .ToListAsync(cancellationToken);

        return [.. teams.Select(t => new TeamDto(
            t.Id,
            t.Name,
            t.Description,
            t.AutoAssign,
            t.Id == defaultTeamId,
            [.. members.Where(m => m.TeamId == t.Id).Select(m => m.Dto)]))];
    }

    /// <summary>El round-robin es una función de plan: activar AutoAssign sin ella da 403.</summary>
    public static void EnsureAutoAssignAllowed(ITenantContext tenant, bool autoAssign)
    {
        if (autoAssign)
        {
            PlanGuard.EnsureIncludes(tenant.Tenant, PlanFeatures.RoundRobinAssignment);
        }
    }
}

public abstract class TeamValidatorBase<T> : AbstractValidator<T>
{
    protected void ValidateTeam(System.Linq.Expressions.Expression<Func<T, string>> name, System.Linq.Expressions.Expression<Func<T, string?>> description)
    {
        RuleFor(name)
            .NotEmpty().WithMessage("El nombre del equipo es obligatorio.")
            .MaximumLength(Team.NameMaxLength).WithMessage($"El nombre del equipo no puede superar {Team.NameMaxLength} caracteres.");
        RuleFor(description)
            .MaximumLength(Team.DescriptionMaxLength).WithMessage($"La descripción no puede superar {Team.DescriptionMaxLength} caracteres.");
    }
}

// ---------- Listado ----------

/// <summary>Equipos con sus miembros y su disponibilidad.</summary>
public sealed record ListTeamsQuery : IQuery<IReadOnlyList<TeamDto>>;

public sealed class ListTeamsHandler(ITenantDbContext db) : IQueryHandler<ListTeamsQuery, IReadOnlyList<TeamDto>>
{
    public async ValueTask<IReadOnlyList<TeamDto>> Handle(ListTeamsQuery query, CancellationToken cancellationToken) =>
        await TeamQueries.ListAsync(db, teamId: null, cancellationToken);
}

// ---------- Alta y edición ----------

public sealed record CreateTeamCommand(string Name, string? Description, bool AutoAssign) : ICommand<TeamDto>;

public sealed class CreateTeamValidator : TeamValidatorBase<CreateTeamCommand>
{
    public CreateTeamValidator() => ValidateTeam(x => x.Name, x => x.Description);
}

public sealed class CreateTeamHandler(ITenantDbContext db, ITenantContext tenant) : ICommandHandler<CreateTeamCommand, TeamDto>
{
    public async ValueTask<TeamDto> Handle(CreateTeamCommand command, CancellationToken cancellationToken)
    {
        TeamQueries.EnsureAutoAssignAllowed(tenant, command.AutoAssign);
        var name = command.Name.Trim();
        if (await db.Teams.AnyAsync(t => t.Name == name, cancellationToken))
        {
            throw new ConflictException(TeamQueries.NameTaken);
        }

        var team = Team.Create(name, command.Description, command.AutoAssign);
        db.Teams.Add(team);
        try
        {
            await db.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateException ex)
        {
            throw new ConflictException(TeamQueries.NameTaken, ex);
        }

        return await TeamQueries.LoadAsync(db, team.Id, cancellationToken);
    }
}

public sealed record UpdateTeamCommand(Guid Id, string Name, string? Description, bool AutoAssign) : ICommand<TeamDto>;

public sealed class UpdateTeamValidator : TeamValidatorBase<UpdateTeamCommand>
{
    public UpdateTeamValidator() => ValidateTeam(x => x.Name, x => x.Description);
}

public sealed class UpdateTeamHandler(ITenantDbContext db, ITenantContext tenant) : ICommandHandler<UpdateTeamCommand, TeamDto>
{
    public async ValueTask<TeamDto> Handle(UpdateTeamCommand command, CancellationToken cancellationToken)
    {
        var team = await db.Teams.FirstOrDefaultAsync(t => t.Id == command.Id, cancellationToken)
            ?? throw new NotFoundException(TeamQueries.NotFound);

        // Mantener AutoAssign ya activo no exige el plan (un downgrade no debe bloquear editar el nombre).
        TeamQueries.EnsureAutoAssignAllowed(tenant, command.AutoAssign && !team.AutoAssign);

        var name = command.Name.Trim();
        if (await db.Teams.AnyAsync(t => t.Name == name && t.Id != team.Id, cancellationToken))
        {
            throw new ConflictException(TeamQueries.NameTaken);
        }

        team.Update(name, command.Description, command.AutoAssign);
        try
        {
            await db.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateException ex) when (ex is not DbUpdateConcurrencyException)
        {
            throw new ConflictException(TeamQueries.NameTaken, ex);
        }

        return await TeamQueries.LoadAsync(db, team.Id, cancellationToken);
    }
}

// ---------- Baja ----------

/// <summary>Borra un equipo sin tickets que no sea el equipo por defecto. Sus membresías se borran en cascada.</summary>
public sealed record DeleteTeamCommand(Guid Id) : ICommand;

public sealed class DeleteTeamHandler(ITenantDbContext db) : ICommandHandler<DeleteTeamCommand>
{
    public async ValueTask<Unit> Handle(DeleteTeamCommand command, CancellationToken cancellationToken)
    {
        var team = await db.Teams.FirstOrDefaultAsync(t => t.Id == command.Id, cancellationToken)
            ?? throw new NotFoundException(TeamQueries.NotFound);

        if (await db.Settings.AnyAsync(s => s.DefaultTeamId == team.Id, cancellationToken))
        {
            throw new DomainException("No se puede borrar el equipo por defecto. Elija otro en los ajustes primero.");
        }

        if (await db.Tickets.AnyAsync(t => t.TeamId == team.Id, cancellationToken))
        {
            throw new DomainException("No se puede borrar un equipo con tickets. Muévalos a otro equipo primero.");
        }

        db.Teams.Remove(team);
        await db.SaveChangesAsync(cancellationToken);
        return Unit.Value;
    }
}

// ---------- Miembros ----------

public sealed record AddTeamMemberCommand(Guid TeamId, Guid UserId) : ICommand;

public sealed class AddTeamMemberHandler(ITenantDbContext db) : ICommandHandler<AddTeamMemberCommand>
{
    public async ValueTask<Unit> Handle(AddTeamMemberCommand command, CancellationToken cancellationToken)
    {
        var team = await db.Teams.Include(t => t.Members).FirstOrDefaultAsync(t => t.Id == command.TeamId, cancellationToken)
            ?? throw new NotFoundException(TeamQueries.NotFound);

        // Inexistente, de otro tenant, inactivo o cliente: el mismo 422, sin revelar cuál.
        var isActiveAgent = await db.Users.AnyAsync(u => u.Id == command.UserId && u.IsActive && u.Role != Role.Customer, cancellationToken);
        if (!isActiveAgent)
        {
            throw new DomainException("Solo se pueden agregar agentes activos del helpdesk.");
        }

        team.AddMember(command.UserId);

        // La disponibilidad es del agente: el equipo nuevo hereda la que tiene en los demás.
        var availability = await db.TeamMembers.Where(m => m.UserId == command.UserId).Select(m => (bool?)m.IsAvailable).FirstOrDefaultAsync(cancellationToken);
        if (availability is false)
        {
            team.Members.Single(m => m.UserId == command.UserId).SetAvailability(false);
        }

        await db.SaveChangesAsync(cancellationToken);
        return Unit.Value;
    }
}

public sealed record RemoveTeamMemberCommand(Guid TeamId, Guid UserId) : ICommand;

public sealed class RemoveTeamMemberHandler(ITenantDbContext db) : ICommandHandler<RemoveTeamMemberCommand>
{
    public async ValueTask<Unit> Handle(RemoveTeamMemberCommand command, CancellationToken cancellationToken)
    {
        var team = await db.Teams.Include(t => t.Members).FirstOrDefaultAsync(t => t.Id == command.TeamId, cancellationToken)
            ?? throw new NotFoundException(TeamQueries.NotFound);

        if (!team.RemoveMember(command.UserId))
        {
            throw new NotFoundException("El usuario no pertenece al equipo.");
        }

        await db.SaveChangesAsync(cancellationToken);
        return Unit.Value;
    }
}
