using DeskHub.Domain.Catalog;
using DeskHub.Domain.Settings;
using DeskHub.Domain.Sla;
using DeskHub.Domain.Teams;
using DeskHub.Domain.Users;
using DeskHub.Infrastructure.Persistence.Tenants;
using Microsoft.EntityFrameworkCore;

namespace DeskHub.Infrastructure.MultiTenancy;

/// <summary>
/// Datos iniciales de un tenant recién aprovisionado: política SLA por defecto, equipo de entrada,
/// ajustes y el usuario Owner. Cada paso comprueba si ya existe, así que se puede repetir.
/// </summary>
public static class TenantDataSeeder
{
    public static async Task SeedAsync(TenantDbContext db, Tenant tenant, DateTimeOffset now, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(db);
        ArgumentNullException.ThrowIfNull(tenant);

        if (!await db.SlaPolicies.AnyAsync(cancellationToken))
        {
            db.SlaPolicies.Add(SlaPolicy.CreateDefault());
        }

        var team = await db.Teams.Include(t => t.Members).FirstOrDefaultAsync(cancellationToken);
        if (team is null)
        {
            team = Team.Create(Team.DefaultName, "Equipo de entrada de los tickets nuevos.");
            db.Teams.Add(team);
        }

        if (!await db.Settings.AnyAsync(cancellationToken))
        {
            db.Settings.Add(TenantSettings.CreateDefault(tenant.Name, team.Id));
        }

        if (tenant.PendingOwner is { } owner && !await db.Users.AnyAsync(u => u.Email == owner.Email, cancellationToken))
        {
            var user = User.Create(owner.Email, owner.FullName, owner.PasswordHash, Role.Owner, now);
            db.Users.Add(user);
            team.AddMember(user.Id);
        }

        await db.SaveChangesAsync(cancellationToken);
    }
}
