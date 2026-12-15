using System.Net;
using System.Net.Http.Json;
using DeskHub.Api.Endpoints;
using DeskHub.Api.IntegrationTests.Infrastructure;
using DeskHub.Application.Common;
using DeskHub.Application.Features.Users;
using DeskHub.Domain.Users;
using Microsoft.Extensions.DependencyInjection;

namespace DeskHub.Api.IntegrationTests.Users;

public sealed class UserManagementTests(DeskHubFixture fixture)
{
    [Fact]
    public async Task Admin_CreaAgentesYClientes_PeroNoAdmins()
    {
        var tenant = await fixture.CreateTenantAsync();
        var admin = await fixture.CreateUserAsync(tenant, "Admin");
        using var client = await fixture.LoginAsync(tenant, admin);

        (await client.PostAsJsonAsync("/api/users", NewUser("Agent"))).StatusCode.Should().Be(HttpStatusCode.Created);
        (await client.PostAsJsonAsync("/api/users", NewUser("Customer"))).StatusCode.Should().Be(HttpStatusCode.Created);
        await (await client.PostAsJsonAsync("/api/users", NewUser("Admin"))).ShouldBeProblemAsync(HttpStatusCode.Forbidden);
    }

    [Fact]
    public async Task NadieCreaUnOwner_YUnCorreoRepetidoDa409()
    {
        var tenant = await fixture.CreateTenantAsync();
        using var owner = await fixture.LoginAsync(tenant);

        var problem = await (await owner.PostAsJsonAsync("/api/users", NewUser("Owner"))).ShouldBeProblemAsync(HttpStatusCode.UnprocessableEntity);
        problem.GetProperty("detail").GetString().Should().Contain("único Owner");

        var duplicate = NewUser("Agent") with { email = tenant.OwnerEmail };
        await (await owner.PostAsJsonAsync("/api/users", duplicate)).ShouldBeProblemAsync(HttpStatusCode.Conflict);
    }

    [Fact]
    public async Task Desactivar_RevocaElRefresh_YBloqueaElLogin()
    {
        var tenant = await fixture.CreateTenantAsync();
        var agent = await fixture.CreateUserAsync(tenant, "Agent");
        using var agentClient = fixture.ClientFor(tenant.Slug);
        (await agentClient.PostAsJsonAsync("/api/auth/login", new LoginRequest(agent.Email, agent.Password))).EnsureSuccessStatusCode();
        using var owner = await fixture.LoginAsync(tenant);

        var updated = await (await owner.PatchAsJsonAsync($"/api/users/{agent.Id}", new { isActive = false }))
            .ShouldBeAsync<UserDto>(HttpStatusCode.OK);

        updated.IsActive.Should().BeFalse();
        await (await agentClient.PostAsync("/api/auth/refresh", null)).ShouldBeProblemAsync(HttpStatusCode.Unauthorized);
        await (await agentClient.PostAsJsonAsync("/api/auth/login", new LoginRequest(agent.Email, agent.Password)))
            .ShouldBeProblemAsync(HttpStatusCode.Unauthorized);
    }

    [Fact]
    public async Task CambiarElRol_RevocaElRefresh()
    {
        var tenant = await fixture.CreateTenantAsync();
        var agent = await fixture.CreateUserAsync(tenant, "Agent");
        using var agentClient = fixture.ClientFor(tenant.Slug);
        (await agentClient.PostAsJsonAsync("/api/auth/login", new LoginRequest(agent.Email, agent.Password))).EnsureSuccessStatusCode();
        using var owner = await fixture.LoginAsync(tenant);

        (await owner.PatchAsJsonAsync($"/api/users/{agent.Id}", new { role = "Admin" })).EnsureSuccessStatusCode();

        await (await agentClient.PostAsync("/api/auth/refresh", null)).ShouldBeProblemAsync(HttpStatusCode.Unauthorized);
        using var relogin = await fixture.LoginAsync(tenant, agent);
        (await relogin.GetFromJsonAsync<Application.Features.Auth.MeDto>("/api/me"))!.Role.Should().Be("Admin");
    }

    [Fact]
    public async Task Admin_NoTocaAlOwnerNiAOtroAdmin_YNadieSeDesactivaASiMismo()
    {
        var tenant = await fixture.CreateTenantAsync();
        var admin = await fixture.CreateUserAsync(tenant, "Admin");
        var otherAdmin = await fixture.CreateUserAsync(tenant, "Admin");
        using var client = await fixture.LoginAsync(tenant, admin);
        var ownerId = (await client.GetFromJsonAsync<PagedResult<UserDto>>("/api/users?role=owner", HttpAssertions.JsonOptions))!.Items.Single().Id;

        await (await client.PatchAsJsonAsync($"/api/users/{ownerId}", new { fullName = "Otro" })).ShouldBeProblemAsync(HttpStatusCode.Forbidden);
        await (await client.PatchAsJsonAsync($"/api/users/{otherAdmin.Id}", new { isActive = false })).ShouldBeProblemAsync(HttpStatusCode.Forbidden);

        var self = await (await client.PatchAsJsonAsync($"/api/users/{admin.Id}", new { isActive = false }))
            .ShouldBeProblemAsync(HttpStatusCode.UnprocessableEntity);
        self.GetProperty("detail").GetString().Should().Be("No puede desactivarse ni cambiar su propio rol.");

        (await client.PatchAsJsonAsync($"/api/users/{admin.Id}", new { fullName = "Admin Renombrado" })).StatusCode
            .Should().Be(HttpStatusCode.OK, "sí puede cambiar su propio nombre");
    }

    [Fact]
    public async Task BajarACliente_UnAgenteConTicketsActivos_Da422()
    {
        var tenant = await fixture.CreateTenantAsync();
        var agent = await fixture.CreateUserAsync(tenant, "Agent");
        await using (var scope = await DeskHubFixture.TenantScopeAsync(fixture.Factory.Services, tenant.Slug))
        {
            var db = scope.ServiceProvider.GetRequiredService<DeskHub.Infrastructure.Persistence.Tenants.TenantDbContext>();
            var policy = db.SlaPolicies.First();
            var ticket = DeskHub.Domain.Tickets.Ticket.Create("Asunto", "Descripción", agent.Id, null, policy, null, DateTimeOffset.UtcNow);
            ticket.Assign(agent.Id, null, automatic: false, DateTimeOffset.UtcNow);
            db.Tickets.Add(ticket);
            await db.SaveChangesAsync(TestContext.Current.CancellationToken);
        }

        using var owner = await fixture.LoginAsync(tenant);

        var problem = await (await owner.PatchAsJsonAsync($"/api/users/{agent.Id}", new { role = "Customer" }))
            .ShouldBeProblemAsync(HttpStatusCode.UnprocessableEntity);
        problem.GetProperty("detail").GetString().Should().Contain("1 ticket(s) activo(s)");
    }

    [Fact]
    public async Task Listado_FiltraPorRolYBusqueda_ConComodinesLiterales()
    {
        var tenant = await fixture.CreateTenantAsync();
        await fixture.CreateUserAsync(tenant, "Agent", "Laura 100% Soporte");
        await fixture.CreateUserAsync(tenant, "Agent", "Pedro Ventas");
        await fixture.CreateUserAsync(tenant, "Customer", "Cliente Uno");
        using var owner = await fixture.LoginAsync(tenant);

        var agents = await owner.GetFromJsonAsync<PagedResult<UserDto>>("/api/users?role=Agent&pageSize=1&page=2", HttpAssertions.JsonOptions);
        agents!.Total.Should().Be(2);
        agents.Items.Should().ContainSingle();

        var percent = await owner.GetFromJsonAsync<PagedResult<UserDto>>("/api/users?q=%25", HttpAssertions.JsonOptions);
        percent!.Items.Select(u => u.FullName).Should().Equal("Laura 100% Soporte");

        await (await owner.GetAsync("/api/users?role=1")).ShouldBeProblemAsync(HttpStatusCode.BadRequest);
        await (await owner.GetAsync("/api/users?pageSize=101")).ShouldBeProblemAsync(HttpStatusCode.BadRequest);
    }

    [Fact]
    public async Task Lookup_SoloActivos_MaximoVeinte_YAgenteSinUsersManage()
    {
        var tenant = await fixture.CreateTenantAsync();
        var agent = await fixture.CreateUserAsync(tenant, "Agent");
        var inactive = await fixture.CreateUserAsync(tenant, "Customer", "Cliente Inactivo");
        using (var owner = await fixture.LoginAsync(tenant))
        {
            (await owner.PatchAsJsonAsync($"/api/users/{inactive.Id}", new { isActive = false })).EnsureSuccessStatusCode();
            for (var i = 0; i < 21; i++)
            {
                (await owner.PostAsJsonAsync("/api/users", NewUser("Customer"))).EnsureSuccessStatusCode();
            }
        }

        using var client = await fixture.LoginAsync(tenant, agent);
        var customers = await client.GetFromJsonAsync<List<UserLookupDto>>("/api/users/lookup?kind=customers");
        customers.Should().HaveCount(LookupUsersHandler.MaxResults).And.OnlyContain(u => u.Role == "Customer" && u.FullName != "Cliente Inactivo");

        var agents = await client.GetFromJsonAsync<List<UserLookupDto>>("/api/users/lookup?kind=agents");
        agents.Should().HaveCount(2).And.Contain(u => u.Role == "Owner");

        await (await client.GetAsync("/api/users")).ShouldBeProblemAsync(HttpStatusCode.Forbidden);
    }

    private static NewUserBody NewUser(string role) =>
        new($"{role.ToLowerInvariant()}{Guid.NewGuid():N}@x.test", $"{role} Nuevo", role, "Usuario12345");

#pragma warning disable IDE1006, SA1300 // Propiedades en camelCase: son el cuerpo JSON tal cual.
    private sealed record NewUserBody(string email, string fullName, string role, string password);
#pragma warning restore IDE1006, SA1300
}
