using DeskHub.Domain.Settings;
using DeskHub.Domain.Sla;
using DeskHub.Domain.Teams;
using DeskHub.Domain.Users;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace DeskHub.Infrastructure.Persistence.Tenants.Configurations;

internal sealed class TeamConfiguration : IEntityTypeConfiguration<Team>
{
    public void Configure(EntityTypeBuilder<Team> b)
    {
        b.ToTable("Teams");
        b.HasKey(t => t.Id);
        b.Property(t => t.Name).HasMaxLength(Team.NameMaxLength).IsRequired();
        b.HasIndex(t => t.Name).IsUnique();
        b.Property(t => t.Description).HasMaxLength(Team.DescriptionMaxLength);
        b.HasOne<SlaPolicy>().WithMany().HasForeignKey(t => t.SlaPolicyId).OnDelete(DeleteBehavior.SetNull);
        b.HasMany(t => t.Members).WithOne().HasForeignKey(m => m.TeamId).OnDelete(DeleteBehavior.Cascade);
        b.Navigation(t => t.Members).HasField("_members");
    }
}

internal sealed class TeamMemberConfiguration : IEntityTypeConfiguration<TeamMember>
{
    public void Configure(EntityTypeBuilder<TeamMember> b)
    {
        b.ToTable("TeamMembers");
        b.HasKey(m => new { m.TeamId, m.UserId });
        b.Property(m => m.RowVersion).IsRowVersion();
        b.HasIndex(m => m.UserId);
        b.HasOne<User>().WithMany().HasForeignKey(m => m.UserId).OnDelete(DeleteBehavior.Cascade);
    }
}

internal sealed class SlaPolicyConfiguration : IEntityTypeConfiguration<SlaPolicy>
{
    public void Configure(EntityTypeBuilder<SlaPolicy> b)
    {
        b.ToTable("SlaPolicies");
        b.HasKey(p => p.Id);
        b.Property(p => p.Name).HasMaxLength(SlaPolicy.NameMaxLength).IsRequired();
        b.HasIndex(p => p.Name).IsUnique();

        // Una sola política por defecto por tenant.
        b.HasIndex(p => p.IsDefault).IsUnique().HasFilter("[IsDefault] = 1");

        b.OwnsMany(p => p.Targets, t =>
        {
            t.ToJson("Targets");
            t.Property(x => x.Priority).HasConversion<string>();
        });
        b.Navigation(p => p.Targets).HasField("_targets");
    }
}

internal sealed class TenantSettingsConfiguration : IEntityTypeConfiguration<TenantSettings>
{
    public void Configure(EntityTypeBuilder<TenantSettings> b)
    {
        b.ToTable("Settings");
        b.HasKey(s => s.Id);
        b.Property(s => s.DisplayName).HasMaxLength(100).IsRequired();
        b.Property(s => s.TimeZone).HasMaxLength(64).IsRequired();
        b.HasOne<Team>().WithMany().HasForeignKey(s => s.DefaultTeamId).OnDelete(DeleteBehavior.SetNull);
    }
}
