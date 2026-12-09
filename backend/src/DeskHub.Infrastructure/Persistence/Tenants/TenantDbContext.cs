using System.Reflection;
using DeskHub.Application.Abstractions;
using DeskHub.Domain.Notifications;
using DeskHub.Domain.Settings;
using DeskHub.Domain.Sla;
using DeskHub.Domain.Teams;
using DeskHub.Domain.Tickets;
using DeskHub.Domain.Users;
using DeskHub.Domain.Views;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace DeskHub.Infrastructure.Persistence.Tenants;

/// <summary>
/// Datos de un tenant. El modelo NO declara schema: cada tenant se conecta con su propio usuario
/// de base de datos, cuyo DEFAULT_SCHEMA es el suyo, y SQL Server resuelve <c>[Tickets]</c> como
/// <c>[tenant_x].[Tickets]</c>. Un solo modelo y unas solas migraciones sirven a todos los tenants.
/// </summary>
public sealed class TenantDbContext(DbContextOptions<TenantDbContext> options) : DbContext(options), ITenantDbContext
{
    public const string TicketNumberSequence = "TicketNumbers";

    private static readonly Lazy<string?> LatestMigrationId = new(() => typeof(TenantDbContext).Assembly
        .GetTypes()
        .Where(t => t.GetCustomAttribute<DbContextAttribute>()?.ContextType == typeof(TenantDbContext))
        .Select(t => t.GetCustomAttribute<MigrationAttribute>()?.Id)
        .OfType<string>()
        .Order(StringComparer.Ordinal)
        .LastOrDefault());

    /// <summary>Última migración del modelo de tenant; un tenant con otra versión está desactualizado.</summary>
    public static string? LatestMigration => LatestMigrationId.Value;

    public DbSet<User> Users => Set<User>();

    public DbSet<RefreshToken> RefreshTokens => Set<RefreshToken>();

    public DbSet<Team> Teams => Set<Team>();

    public DbSet<TeamMember> TeamMembers => Set<TeamMember>();

    public DbSet<Ticket> Tickets => Set<Ticket>();

    public DbSet<TicketComment> TicketComments => Set<TicketComment>();

    public DbSet<Attachment> Attachments => Set<Attachment>();

    public DbSet<TicketActivity> TicketActivities => Set<TicketActivity>();

    public DbSet<SlaPolicy> SlaPolicies => Set<SlaPolicy>();

    public DbSet<SavedView> SavedViews => Set<SavedView>();

    public DbSet<Notification> Notifications => Set<Notification>();

    public DbSet<TenantSettings> Settings => Set<TenantSettings>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        // Sin HasDefaultSchema a propósito: ver el comentario de la clase.
        modelBuilder.HasSequence<long>(TicketNumberSequence).StartsAt(1).IncrementsBy(1);
        modelBuilder.ApplyConfigurationsFromAssembly(
            typeof(TenantDbContext).Assembly,
            t => t.Namespace == typeof(TenantDbContext).Namespace + ".Configurations");
    }
}
