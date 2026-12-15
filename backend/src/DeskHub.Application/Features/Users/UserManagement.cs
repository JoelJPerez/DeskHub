using DeskHub.Application.Abstractions;
using DeskHub.Application.Common;
using DeskHub.Domain.Tickets;
using DeskHub.Domain.Users;
using FluentValidation;
using Mediator;
using Microsoft.EntityFrameworkCore;

namespace DeskHub.Application.Features.Users;

public sealed record UserDto(Guid Id, string Email, string FullName, string Role, bool IsActive, DateTimeOffset CreatedAt, DateTimeOffset? LastLoginAt)
{
    public static UserDto From(User user)
    {
        ArgumentNullException.ThrowIfNull(user);
        return new(user.Id, user.Email, user.FullName, user.Role.ToString(), user.IsActive, user.CreatedAt, user.LastLoginAt);
    }
}

// ---------- Listado ----------

/// <summary>Usuarios del helpdesk, paginados y filtrables (administración).</summary>
public sealed record ListUsersQuery(Role? Role = null, bool? IsActive = null, string? Q = null, int Page = 1, int PageSize = Paging.DefaultPageSize)
    : IQuery<PagedResult<UserDto>>;

public sealed class ListUsersValidator : AbstractValidator<ListUsersQuery>
{
    public ListUsersValidator()
    {
        RuleFor(x => x.Role).IsInEnum().WithMessage("El rol no es válido.");
        RuleFor(x => x.Q).MaximumLength(100).WithMessage("La búsqueda no puede superar 100 caracteres.");
        RuleFor(x => x.Page).ValidPage();
        RuleFor(x => x.PageSize).ValidPageSize();
    }
}

public sealed class ListUsersHandler(ITenantDbContext db) : IQueryHandler<ListUsersQuery, PagedResult<UserDto>>
{
    public async ValueTask<PagedResult<UserDto>> Handle(ListUsersQuery query, CancellationToken cancellationToken)
    {
        var users = db.Users.AsNoTracking();
        if (query.Role is { } role)
        {
            users = users.Where(u => u.Role == role);
        }

        if (query.IsActive is { } active)
        {
            users = users.Where(u => u.IsActive == active);
        }

        if (!string.IsNullOrWhiteSpace(query.Q))
        {
            var pattern = Paging.LikeContains(query.Q);
            users = users.Where(u => EF.Functions.Like(u.FullName, pattern) || EF.Functions.Like(u.Email, pattern));
        }

        return await users
            .OrderBy(u => u.FullName).ThenBy(u => u.Id)
            .Select(u => new UserDto(u.Id, u.Email, u.FullName, u.Role.ToString(), u.IsActive, u.CreatedAt, u.LastLoginAt))
            .ToPagedAsync(query.Page, query.PageSize, cancellationToken);
    }
}

// ---------- Alta ----------

/// <summary>Un Admin da de alta agentes y clientes; solo el Owner crea Admins. Nadie crea un Owner.</summary>
public sealed record CreateUserCommand(string Email, string FullName, Role Role, string Password) : ICommand<UserDto>;

public sealed class CreateUserValidator : AbstractValidator<CreateUserCommand>
{
    public CreateUserValidator()
    {
        RuleFor(x => x.Email).ValidEmail();
        RuleFor(x => x.FullName).PersonName();
        RuleFor(x => x.Role).IsInEnum().WithMessage("El rol no es válido.");
        RuleFor(x => x.Password).StrongPassword();
    }
}

public sealed class CreateUserHandler(ITenantDbContext db, ICurrentUser currentUser, IPasswordHasher passwordHasher, TimeProvider clock)
    : ICommandHandler<CreateUserCommand, UserDto>
{
    internal const string EmailTaken = "Ya existe un usuario con ese correo.";

    public async ValueTask<UserDto> Handle(CreateUserCommand command, CancellationToken cancellationToken)
    {
        UserManagementRules.EnsureNotOwnerRole(command.Role);
        if (!UserManagementRules.CanGrant(currentUser.Role, command.Role))
        {
            throw new ForbiddenException(UserRules.CannotGrant(command.Role));
        }

        var email = User.NormalizeEmail(command.Email);
        if (await db.Users.AnyAsync(u => u.Email == email, cancellationToken))
        {
            throw new ConflictException(EmailTaken);
        }

        var user = User.Create(email, command.FullName, passwordHasher.Hash(command.Password), command.Role, clock.GetUtcNow());
        db.Users.Add(user);
        try
        {
            await db.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateException ex)
        {
            throw new ConflictException(EmailTaken, ex);
        }

        return UserDto.From(user);
    }
}

// ---------- Edición ----------

/// <summary>
/// Renombra, cambia el rol o activa/desactiva. Cambiar el rol o desactivar revoca los refresh tokens:
/// el access token vigente sigue válido como máximo hasta que expire (15 minutos).
/// </summary>
public sealed record UpdateUserCommand(Guid Id, string? FullName, Role? Role, bool? IsActive) : ICommand<UserDto>;

public sealed class UpdateUserValidator : AbstractValidator<UpdateUserCommand>
{
    public UpdateUserValidator()
    {
        RuleFor(x => x).Must(x => x.FullName is not null || x.Role is not null || x.IsActive is not null)
            .WithName("body").WithMessage("Indique al menos un campo para actualizar.");
        RuleFor(x => x.FullName!).PersonName().When(x => x.FullName is not null);
        RuleFor(x => x.Role).IsInEnum().WithMessage("El rol no es válido.");
    }
}

public sealed class UpdateUserHandler(ITenantDbContext db, ICurrentUser currentUser, TimeProvider clock) : ICommandHandler<UpdateUserCommand, UserDto>
{
    private static readonly TicketStatus[] ActiveStatuses = [TicketStatus.New, TicketStatus.Open, TicketStatus.Pending];

    public async ValueTask<UserDto> Handle(UpdateUserCommand command, CancellationToken cancellationToken)
    {
        var user = await db.Users.FirstOrDefaultAsync(u => u.Id == command.Id, cancellationToken)
            ?? throw new NotFoundException("El usuario no existe.");

        var self = user.Id == currentUser.UserId;
        if (self && (command.Role is not null || command.IsActive is not null))
        {
            UserManagementRules.EnsureNotSelf(currentUser.UserId, user.Id);
        }

        if (!self && !UserManagementRules.CanManage(currentUser.Role, user.Role))
        {
            throw new ForbiddenException("No puede modificar a un usuario con ese rol.");
        }

        if (command.FullName is not null)
        {
            user.Rename(command.FullName);
        }

        var revokeSessions = false;
        if (command.Role is { } role && role != user.Role)
        {
            UserManagementRules.EnsureNotOwnerRole(role);
            if (!UserManagementRules.CanGrant(currentUser.Role, role))
            {
                throw new ForbiddenException(UserRules.CannotGrant(role));
            }

            if (role == Role.Customer)
            {
                await DemoteToCustomerAsync(user, cancellationToken);
            }

            user.ChangeRole(role);
            revokeSessions = true;
        }

        if (command.IsActive is { } active && active != user.IsActive)
        {
            if (active)
            {
                user.Activate();
            }
            else
            {
                user.Deactivate();
                revokeSessions = true;
            }
        }

        if (revokeSessions)
        {
            var now = clock.GetUtcNow();
            var tokens = await db.RefreshTokens.Where(t => t.UserId == user.Id && t.RevokedAt == null).ToListAsync(cancellationToken);
            tokens.ForEach(t => t.Revoke(now));
        }

        await db.SaveChangesAsync(cancellationToken);
        return UserDto.From(user);
    }

    /// <summary>Un cliente no puede quedar con tickets asignados ni en equipos.</summary>
    private async Task DemoteToCustomerAsync(User user, CancellationToken cancellationToken)
    {
        var assigned = await db.Tickets.CountAsync(t => t.AssigneeId == user.Id && ActiveStatuses.Contains(t.Status), cancellationToken);
        if (assigned > 0)
        {
            throw new Domain.Common.DomainException(
                $"El usuario tiene {assigned} ticket(s) activo(s) asignado(s). Reasígnelos antes de convertirlo en cliente.");
        }

        var memberships = await db.TeamMembers.Where(m => m.UserId == user.Id).ToListAsync(cancellationToken);
        db.TeamMembers.RemoveRange(memberships);
    }
}

// ---------- Búsqueda para agentes ----------

public enum UserLookupKind
{
    Agents,
    Customers,
}

public sealed record UserLookupDto(Guid Id, string FullName, string Email, string Role);

/// <summary>
/// Búsqueda liviana para los selectores del panel del agente (asignar, crear en nombre de un cliente).
/// Solo usuarios activos, como máximo 20.
/// </summary>
public sealed record LookupUsersQuery(UserLookupKind Kind, string? Q = null) : IQuery<IReadOnlyList<UserLookupDto>>;

public sealed class LookupUsersValidator : AbstractValidator<LookupUsersQuery>
{
    public LookupUsersValidator()
    {
        RuleFor(x => x.Kind).IsInEnum().WithMessage("El tipo debe ser 'agents' o 'customers'.");
        RuleFor(x => x.Q).MaximumLength(100).WithMessage("La búsqueda no puede superar 100 caracteres.");
    }
}

public sealed class LookupUsersHandler(ITenantDbContext db) : IQueryHandler<LookupUsersQuery, IReadOnlyList<UserLookupDto>>
{
    public const int MaxResults = 20;

    public async ValueTask<IReadOnlyList<UserLookupDto>> Handle(LookupUsersQuery query, CancellationToken cancellationToken)
    {
        var users = db.Users.AsNoTracking().Where(u => u.IsActive);
        users = query.Kind == UserLookupKind.Customers
            ? users.Where(u => u.Role == Role.Customer)
            : users.Where(u => u.Role != Role.Customer);

        if (!string.IsNullOrWhiteSpace(query.Q))
        {
            var pattern = Paging.LikeContains(query.Q);
            users = users.Where(u => EF.Functions.Like(u.FullName, pattern) || EF.Functions.Like(u.Email, pattern));
        }

        return await users
            .OrderBy(u => u.FullName).ThenBy(u => u.Id)
            .Take(MaxResults)
            .Select(u => new UserLookupDto(u.Id, u.FullName, u.Email, u.Role.ToString()))
            .ToListAsync(cancellationToken);
    }
}

internal static class UserRules
{
    public static string CannotGrant(Role role) => role == Role.Admin
        ? "Solo el Owner puede crear o promover administradores."
        : "No puede otorgar ese rol.";
}
