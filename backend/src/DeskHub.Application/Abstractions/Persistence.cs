using DeskHub.Domain.Catalog;
using DeskHub.Domain.Notifications;
using DeskHub.Domain.Settings;
using DeskHub.Domain.Sla;
using DeskHub.Domain.Teams;
using DeskHub.Domain.Tickets;
using DeskHub.Domain.Users;
using DeskHub.Domain.Views;
using Microsoft.EntityFrameworkCore;

namespace DeskHub.Application.Abstractions;

/// <summary>Catálogo de la plataforma (schema <c>catalog</c>), accedido con el usuario <c>deskhub_app</c>.</summary>
public interface ICatalogDbContext
{
    DbSet<Tenant> Tenants { get; }

    DbSet<Plan> Plans { get; }

    DbSet<Subscription> Subscriptions { get; }

    DbSet<Invoice> Invoices { get; }

    Task<int> SaveChangesAsync(CancellationToken cancellationToken = default);
}

/// <summary>
/// Datos del tenant del request. La conexión usa el usuario de base de datos del tenant,
/// cuyo schema por defecto es el suyo: el aislamiento lo garantiza SQL Server.
/// </summary>
public interface ITenantDbContext
{
    DbSet<User> Users { get; }

    DbSet<RefreshToken> RefreshTokens { get; }

    DbSet<Team> Teams { get; }

    DbSet<TeamMember> TeamMembers { get; }

    DbSet<Ticket> Tickets { get; }

    DbSet<TicketComment> TicketComments { get; }

    DbSet<Attachment> Attachments { get; }

    DbSet<TicketActivity> TicketActivities { get; }

    DbSet<SlaPolicy> SlaPolicies { get; }

    DbSet<SavedView> SavedViews { get; }

    DbSet<Notification> Notifications { get; }

    DbSet<TenantSettings> Settings { get; }

    Task<int> SaveChangesAsync(CancellationToken cancellationToken = default);

    /// <summary>Entrada del change tracker (por ejemplo, para recargar una entidad tras un conflicto de concurrencia).</summary>
    Microsoft.EntityFrameworkCore.ChangeTracking.EntityEntry<TEntity> Entry<TEntity>(TEntity entity)
        where TEntity : class;
}
