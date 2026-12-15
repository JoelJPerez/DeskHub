using System.Text.Json;
using System.Text.Json.Serialization;
using DeskHub.Application.Abstractions;
using DeskHub.Application.Common;
using DeskHub.Application.Features.Tickets;
using DeskHub.Domain.Catalog;
using DeskHub.Domain.Users;
using DeskHub.Domain.Views;
using FluentValidation;
using Mediator;
using Microsoft.EntityFrameworkCore;

namespace DeskHub.Application.Features.Views;

public sealed record SavedViewDto(Guid Id, string Name, bool IsShared, bool IsMine, TicketFilter Filters, string? Sort);

/// <summary>
/// Acceso a las vistas: las personales solo las ve su dueño (una ajena no existe: 404) y las compartidas
/// las ven todos los agentes, pero solo las modifica quien tiene <c>views.manage.shared</c>.
/// </summary>
public sealed class SavedViewResolver(ITenantDbContext db, ICurrentUser currentUser)
{
    internal const string NotFound = "La vista no existe.";

    private static readonly JsonSerializerOptions Json = CreateJson();

    public static string Serialize(TicketFilter filter) => JsonSerializer.Serialize(filter, Json);

    public static TicketFilter Deserialize(string json) => JsonSerializer.Deserialize<TicketFilter>(json, Json) ?? TicketFilter.Empty;

    /// <summary>Filtros y orden de una vista visible para el usuario; 404 si no existe o no la ve.</summary>
    public async Task<(TicketFilter Filter, string? Sort)> ResolveAsync(Guid viewId, CancellationToken cancellationToken)
    {
        var view = await FindVisibleAsync(viewId, tracking: false, cancellationToken);
        return (Deserialize(view.Filters), view.Sort);
    }

    public async Task<SavedView> FindVisibleAsync(Guid viewId, bool tracking, CancellationToken cancellationToken)
    {
        var userId = currentUser.UserId;
        var views = tracking ? db.SavedViews : db.SavedViews.AsNoTracking();
        return await views.FirstOrDefaultAsync(v => v.Id == viewId && (v.IsShared || v.OwnerId == userId), cancellationToken)
            ?? throw new NotFoundException(NotFound);
    }

    /// <summary>La vista, con permiso para modificarla: las compartidas exigen <c>views.manage.shared</c>.</summary>
    public async Task<SavedView> FindEditableAsync(Guid viewId, CancellationToken cancellationToken)
    {
        var view = await FindVisibleAsync(viewId, tracking: true, cancellationToken);
        if (view.IsShared && !currentUser.HasPermission(Permissions.Views.ManageShared))
        {
            throw new ForbiddenException("Solo un administrador puede modificar las vistas compartidas.");
        }

        return view;
    }

    public SavedViewDto ToDto(SavedView view)
    {
        ArgumentNullException.ThrowIfNull(view);
        return new(view.Id, view.Name, view.IsShared, view.OwnerId == currentUser.UserId, Deserialize(view.Filters), view.Sort);
    }

    private static JsonSerializerOptions CreateJson()
    {
        var options = new JsonSerializerOptions(JsonSerializerDefaults.Web) { DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull };
        options.Converters.Add(new JsonStringEnumConverter());
        return options;
    }
}

public abstract class SavedViewValidatorBase<T> : AbstractValidator<T>
{
    protected void ValidateView(
        System.Linq.Expressions.Expression<Func<T, string>> name,
        System.Linq.Expressions.Expression<Func<T, TicketFilter>> filters,
        System.Linq.Expressions.Expression<Func<T, string?>> sort)
    {
        RuleFor(name)
            .NotEmpty().WithMessage("El nombre de la vista es obligatorio.")
            .MaximumLength(SavedView.NameMaxLength).WithMessage($"El nombre de la vista no puede superar {SavedView.NameMaxLength} caracteres.");
        RuleFor(filters).NotNull().WithMessage("Los filtros son obligatorios.").SetValidator(new TicketFilterValidator());
        RuleFor(sort).Must(TicketSort.IsValid).WithMessage(TicketSort.Describe());
    }
}

// ---------- Listado ----------

/// <summary>Las vistas personales propias y las compartidas.</summary>
public sealed record ListViewsQuery : IQuery<IReadOnlyList<SavedViewDto>>;

public sealed class ListViewsHandler(ITenantDbContext db, ICurrentUser currentUser, SavedViewResolver resolver)
    : IQueryHandler<ListViewsQuery, IReadOnlyList<SavedViewDto>>
{
    public async ValueTask<IReadOnlyList<SavedViewDto>> Handle(ListViewsQuery query, CancellationToken cancellationToken)
    {
        var userId = currentUser.UserId;
        var views = await db.SavedViews.AsNoTracking()
            .Where(v => v.IsShared || v.OwnerId == userId)
            .OrderBy(v => v.IsShared).ThenBy(v => v.Name)
            .ToListAsync(cancellationToken);
        return [.. views.Select(resolver.ToDto)];
    }
}

// ---------- Alta ----------

public sealed record CreateViewCommand(string Name, TicketFilter Filters, string? Sort, bool IsShared) : ICommand<SavedViewDto>;

public sealed class CreateViewValidator : SavedViewValidatorBase<CreateViewCommand>
{
    public CreateViewValidator() => ValidateView(x => x.Name, x => x.Filters, x => x.Sort);
}

public sealed class CreateViewHandler(ITenantDbContext db, ICurrentUser currentUser, ITenantContext tenant, SavedViewResolver resolver)
    : ICommandHandler<CreateViewCommand, SavedViewDto>
{
    public async ValueTask<SavedViewDto> Handle(CreateViewCommand command, CancellationToken cancellationToken)
    {
        var filters = SavedViewResolver.Serialize(command.Filters);
        SavedView view;
        if (command.IsShared)
        {
            if (!currentUser.HasPermission(Permissions.Views.ManageShared))
            {
                throw new ForbiddenException("Solo un administrador puede crear vistas compartidas.");
            }

            PlanGuard.EnsureIncludes(tenant.Tenant, PlanFeatures.SharedViews);
            view = SavedView.CreateShared(command.Name, filters, command.Sort);
        }
        else
        {
            view = SavedView.CreatePersonal(currentUser.UserId, command.Name, filters, command.Sort);
        }

        db.SavedViews.Add(view);
        await db.SaveChangesAsync(cancellationToken);
        return resolver.ToDto(view);
    }
}

// ---------- Edición y baja ----------

public sealed record UpdateViewCommand(Guid Id, string Name, TicketFilter Filters, string? Sort) : ICommand<SavedViewDto>;

public sealed class UpdateViewValidator : SavedViewValidatorBase<UpdateViewCommand>
{
    public UpdateViewValidator() => ValidateView(x => x.Name, x => x.Filters, x => x.Sort);
}

public sealed class UpdateViewHandler(ITenantDbContext db, SavedViewResolver resolver) : ICommandHandler<UpdateViewCommand, SavedViewDto>
{
    public async ValueTask<SavedViewDto> Handle(UpdateViewCommand command, CancellationToken cancellationToken)
    {
        var view = await resolver.FindEditableAsync(command.Id, cancellationToken);
        view.Update(command.Name, SavedViewResolver.Serialize(command.Filters), command.Sort);
        await db.SaveChangesAsync(cancellationToken);
        return resolver.ToDto(view);
    }
}

public sealed record DeleteViewCommand(Guid Id) : ICommand;

public sealed class DeleteViewHandler(ITenantDbContext db, SavedViewResolver resolver) : ICommandHandler<DeleteViewCommand>
{
    public async ValueTask<Unit> Handle(DeleteViewCommand command, CancellationToken cancellationToken)
    {
        var view = await resolver.FindEditableAsync(command.Id, cancellationToken);
        db.SavedViews.Remove(view);
        await db.SaveChangesAsync(cancellationToken);
        return Unit.Value;
    }
}
