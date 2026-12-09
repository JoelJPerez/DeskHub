using DeskHub.Application.Abstractions;
using DeskHub.Domain.Catalog;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace DeskHub.Infrastructure.Persistence.Catalog;

/// <summary>Catálogo de la plataforma. Todo vive en el schema <c>catalog</c>, con nombres explícitos.</summary>
public sealed class CatalogDbContext(DbContextOptions<CatalogDbContext> options) : DbContext(options), ICatalogDbContext
{
    public const string Schema = "catalog";

    public DbSet<Tenant> Tenants => Set<Tenant>();

    public DbSet<Plan> Plans => Set<Plan>();

    public DbSet<Subscription> Subscriptions => Set<Subscription>();

    public DbSet<Invoice> Invoices => Set<Invoice>();

    /// <summary>Configuración de SQL Server compartida por runtime, migraciones y design-time.</summary>
    public static void ConfigureSqlServer(SqlServerDbContextOptionsBuilder sql)
    {
        ArgumentNullException.ThrowIfNull(sql);
        sql.MigrationsHistoryTable("__EFMigrationsHistory", Schema);
    }

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.HasDefaultSchema(Schema);
        modelBuilder.Entity<Plan>(ConfigurePlan);
        modelBuilder.Entity<Tenant>(ConfigureTenant);
        modelBuilder.Entity<Subscription>(ConfigureSubscription);
        modelBuilder.Entity<Invoice>(ConfigureInvoice);
    }

    private static void ConfigurePlan(EntityTypeBuilder<Plan> b)
    {
        b.ToTable("Plans");
        b.HasKey(p => p.Code);
        b.Property(p => p.Code).HasMaxLength(20);
        b.Property(p => p.Name).HasMaxLength(50).IsRequired();
        b.Property(p => p.MonthlyPriceUsd).HasPrecision(10, 2);
        b.Property(p => p.Features).HasConversion<string>().HasMaxLength(200);
        b.HasData(Plan.All);
    }

    private static void ConfigureTenant(EntityTypeBuilder<Tenant> b)
    {
        b.ToTable("Tenants");
        b.HasKey(t => t.Id);
        b.Property(t => t.Slug).HasMaxLength(TenantSlug.MaxLength).IsRequired();
        b.HasIndex(t => t.Slug).IsUnique();
        b.Property(t => t.Name).HasMaxLength(Tenant.NameMaxLength).IsRequired();
        b.Property(t => t.SchemaName).HasMaxLength(64).IsRequired();
        b.HasIndex(t => t.SchemaName).IsUnique();
        b.Property(t => t.DbUserName).HasMaxLength(64).IsRequired();
        b.Property(t => t.Status).HasConversion<string>().HasMaxLength(20);
        b.Property(t => t.PlanCode).HasMaxLength(20).IsRequired();
        b.Property(t => t.SchemaVersion).HasMaxLength(150);
        b.Property(t => t.LastError).HasMaxLength(Tenant.ErrorMaxLength);
        b.HasOne<Plan>().WithMany().HasForeignKey(t => t.PlanCode).OnDelete(DeleteBehavior.Restrict);

        b.OwnsOne(t => t.PendingOwner, o =>
        {
            o.Property(p => p.FullName).HasColumnName("PendingOwnerName").HasMaxLength(100);
            o.Property(p => p.Email).HasColumnName("PendingOwnerEmail").HasMaxLength(256);
            o.Property(p => p.PasswordHash).HasColumnName("PendingOwnerPasswordHash").HasMaxLength(500);
        });
    }

    private static void ConfigureSubscription(EntityTypeBuilder<Subscription> b)
    {
        b.ToTable("Subscriptions");
        b.HasKey(s => s.Id);
        b.Property(s => s.PlanCode).HasMaxLength(20).IsRequired();
        b.Property(s => s.Status).HasConversion<string>().HasMaxLength(20);
        b.HasIndex(s => s.TenantId);
        b.HasOne<Tenant>().WithMany().HasForeignKey(s => s.TenantId).OnDelete(DeleteBehavior.Cascade);
        b.HasOne<Plan>().WithMany().HasForeignKey(s => s.PlanCode).OnDelete(DeleteBehavior.Restrict);
    }

    private static void ConfigureInvoice(EntityTypeBuilder<Invoice> b)
    {
        b.ToTable("Invoices");
        b.HasKey(i => i.Id);
        b.Property(i => i.Number).HasMaxLength(30).IsRequired();
        b.HasIndex(i => i.Number).IsUnique();
        b.Property(i => i.PlanCode).HasMaxLength(20).IsRequired();
        b.Property(i => i.AmountUsd).HasPrecision(10, 2);
        b.Property(i => i.Status).HasConversion<string>().HasMaxLength(20);
        b.HasIndex(i => new { i.TenantId, i.PeriodStart });
        b.HasOne<Tenant>().WithMany().HasForeignKey(i => i.TenantId).OnDelete(DeleteBehavior.Cascade);
    }
}
