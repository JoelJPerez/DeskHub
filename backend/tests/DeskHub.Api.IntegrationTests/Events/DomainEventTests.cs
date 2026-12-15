using System.Net;
using System.Net.Http.Json;
using DeskHub.Api.Endpoints;
using DeskHub.Api.IntegrationTests.Infrastructure;
using DeskHub.Application.Abstractions;
using DeskHub.Application.Features.Tickets;
using DeskHub.Domain.Tickets;
using DeskHub.Infrastructure.Persistence.Interceptors;
using DeskHub.Infrastructure.Persistence.Tenants;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace DeskHub.Api.IntegrationTests.Events;

/// <summary>
/// Eventos de dominio en dos fases, contra SQL Server real: la actividad se guarda con el cambio y la
/// publicación ocurre solo después del commit. Usa la API con el <see cref="RecordingPublisher"/>.
/// </summary>
public sealed class DomainEventTests(DeskHubFixture fixture)
{
    private RecordingPublisher Publisher => fixture.Publisher;

    [Fact]
    public async Task Guardar_EscribeLaActividad_YPublicaDespuesDelCommit()
    {
        var tenant = await fixture.CreateTenantAsync();
        await using var scope = await Scope(tenant.Slug);
        var db = Db(scope);

        var ticket = await NewTicketAsync(db);
        await db.SaveChangesAsync(TestContext.Current.CancellationToken);

        (await Activities(tenant.Slug, ticket.Id)).Should().Equal(TicketActivityType.Created);
        PublishedFor(ticket).Should().ContainSingle().Which.Should().BeOfType<TicketCreated>()
            .Which.Ticket.Number.Should().BeGreaterThan(0, "el handler post-commit ve el ticket ya guardado");
    }

    [Fact]
    public async Task SiFallaLaActividad_ElCambioTampocoSeGuarda_YNoSePublica()
    {
        var tenant = await fixture.CreateTenantAsync();
        var schema = await SchemaAsync(tenant.Slug);
        await using var scope = await Scope(tenant.Slug);
        var db = Db(scope);
        var ticket = await NewTicketAsync(db);
        await db.SaveChangesAsync(TestContext.Current.CancellationToken);
        var publicados = PublishedFor(ticket).Count;

        await fixture.ExecuteAdminAsync($"""
            CREATE TRIGGER [{schema}].[TR_TicketActivities_Falla] ON [{schema}].[TicketActivities] AFTER INSERT AS
            THROW 50001, 'Actividad rechazada (trigger de prueba).', 1;
            """);

        ticket.ChangeStatus(TicketStatus.Pending, actorId: null, DateTimeOffset.UtcNow);
        var act = () => db.SaveChangesAsync(TestContext.Current.CancellationToken);

        await act.Should().ThrowAsync<DbUpdateException>();
        (await StatusInDb(tenant.Slug, ticket.Id)).Should().Be(TicketStatus.New);
        (await Activities(tenant.Slug, ticket.Id)).Should().Equal(TicketActivityType.Created);
        PublishedFor(ticket).Should().HaveCount(publicados, "un guardado fallido no publica nada");
    }

    [Fact]
    public async Task PorHttp_SiFallaLaActividad_ElCambioDeEstadoDa500_YNoSeGuarda()
    {
        var tenant = await fixture.CreateTenantAsync();
        var schema = await SchemaAsync(tenant.Slug);
        using var client = fixture.RecordingApi.CreateClient(new() { BaseAddress = new Uri($"http://{tenant.Slug}.localhost") });
        var login = await client.PostAsJsonAsync("/api/auth/login", new LoginRequest(tenant.OwnerEmail, tenant.OwnerPassword));
        client.DefaultRequestHeaders.Authorization = new("Bearer", (await login.Content.ReadFromJsonAsync<SessionResponse>())!.AccessToken);
        var ticket = await (await client.PostAsJsonAsync("/api/tickets", new { subject = "Asunto", description = "Descripción" }))
            .ShouldBeAsync<TicketDetailDto>(HttpStatusCode.Created);

        await fixture.ExecuteAdminAsync($"""
            CREATE TRIGGER [{schema}].[TR_TicketActivities_Falla] ON [{schema}].[TicketActivities] AFTER INSERT AS
            THROW 50001, 'Actividad rechazada (trigger de prueba).', 1;
            """);

        await (await client.PostAsJsonAsync($"/api/tickets/{ticket.Id}/status", new { status = "Pending" }))
            .ShouldBeProblemAsync(HttpStatusCode.InternalServerError);

        (await StatusInDb(tenant.Slug, ticket.Id)).Should().Be(TicketStatus.New);
        (await Activities(tenant.Slug, ticket.Id)).Should().Equal(TicketActivityType.Created);
        Publisher.Published.Select(n => n.Event).OfType<TicketStatusChanged>().Should().NotContain(e => e.Ticket.Id == ticket.Id);
    }

    [Fact]
    public async Task ConTransaccion_PublicaEnElCommit_YElRollbackNoDejaNada()
    {
        var tenant = await fixture.CreateTenantAsync();
        await using var scope = await Scope(tenant.Slug);
        var db = Db(scope);
        var ct = TestContext.Current.CancellationToken;

        // Rollback: ni el ticket, ni su actividad, ni publicación.
        await using (var tx = await db.Database.BeginTransactionAsync(ct))
        {
            var descartado = await NewTicketAsync(db);
            await db.SaveChangesAsync(ct);

            (await db.TicketActivities.CountAsync(a => a.TicketId == descartado.Id, ct))
                .Should().Be(1, "dentro de la transacción la actividad ya existe");
            PublishedFor(descartado).Should().BeEmpty("todavía no hay commit");

            await tx.RollbackAsync(ct);

            PublishedFor(descartado).Should().BeEmpty();
            (await Activities(tenant.Slug, descartado.Id)).Should().BeEmpty();
            db.ChangeTracker.Clear();
        }

        // Commit: cada evento se publica una sola vez, aunque haya varios SaveChanges.
        await using (var tx = await db.Database.BeginTransactionAsync(ct))
        {
            var ticket = await NewTicketAsync(db);
            await db.SaveChangesAsync(ct);
            ticket.ChangeStatus(TicketStatus.Open, actorId: null, DateTimeOffset.UtcNow);
            await db.SaveChangesAsync(ct);
            PublishedFor(ticket).Should().BeEmpty();

            await tx.CommitAsync(ct);

            PublishedFor(ticket).Select(e => e.GetType()).Should().Equal(typeof(TicketCreated), typeof(TicketStatusChanged));
            (await Activities(tenant.Slug, ticket.Id)).Should().Equal(TicketActivityType.Created, TicketActivityType.StatusChanged);
        }
    }

    [Fact]
    public async Task SiFallaUnHandler_ElCambioQuedaGuardado_YElErrorEnElLog()
    {
        var tenant = await fixture.CreateTenantAsync();
        await using var scope = await Scope(tenant.Slug);
        var db = Db(scope);
        var ticket = await NewTicketAsync(db);

        Publisher.Fail = true;
        try
        {
            var act = () => db.SaveChangesAsync(TestContext.Current.CancellationToken);
            await act.Should().NotThrowAsync();
        }
        finally
        {
            Publisher.Fail = false;
        }

        (await Activities(tenant.Slug, ticket.Id)).Should().Equal(TicketActivityType.Created);
        fixture.Logs.Entries.Should().Contain(l =>
            l.Category == typeof(DomainEventInterceptor).FullName
            && l.Level == LogLevel.Error
            && l.Message.Contains(nameof(TicketCreated), StringComparison.Ordinal)
            && l.Message.Contains(tenant.Slug, StringComparison.Ordinal));
    }

    [Fact]
    public async Task ConMediatorReal_PublicarNoFalla()
    {
        var tenant = await fixture.CreateTenantAsync();
        await using var scope = await DeskHubFixture.TenantScopeAsync(fixture.Factory.Services, tenant.Slug);
        var db = Db(scope);
        var ticket = await NewTicketAsync(db);

        await db.SaveChangesAsync(TestContext.Current.CancellationToken);

        (await Activities(tenant.Slug, ticket.Id)).Should().Equal(TicketActivityType.Created);
    }

    private Task<AsyncServiceScope> Scope(string slug) => DeskHubFixture.TenantScopeAsync(fixture.RecordingApi.Services, slug);

    private static TenantDbContext Db(AsyncServiceScope scope) => scope.ServiceProvider.GetRequiredService<TenantDbContext>();

    private static async Task<Ticket> NewTicketAsync(TenantDbContext db)
    {
        var requester = await db.Users.FirstAsync();
        var policy = await db.SlaPolicies.FirstAsync();
        var ticket = Ticket.Create("Asunto", "Descripción", requester.Id, teamId: null, policy, requester.Id, DateTimeOffset.UtcNow);
        db.Tickets.Add(ticket);
        return ticket;
    }

    private List<TicketEvent> PublishedFor(Ticket ticket) =>
        [.. Publisher.Published.Select(n => n.Event).OfType<TicketEvent>().Where(e => e.Ticket.Id == ticket.Id)];

    private async Task<string> SchemaAsync(string slug)
    {
        await using var scope = fixture.Factory.Services.CreateAsyncScope();
        var tenant = await scope.ServiceProvider.GetRequiredService<ITenantStore>().FindBySlugAsync(slug);
        return tenant!.SchemaName;
    }

    /// <summary>Lee la actividad con un contexto nuevo, fuera de la transacción del test.</summary>
    private async Task<List<TicketActivityType>> Activities(string slug, Guid ticketId)
    {
        await using var scope = await DeskHubFixture.TenantScopeAsync(fixture.Factory.Services, slug);
        return await Db(scope).TicketActivities.Where(a => a.TicketId == ticketId)
            .OrderBy(a => a.OccurredAt).ThenBy(a => a.Type == TicketActivityType.Created ? 0 : 1)
            .Select(a => a.Type).ToListAsync();
    }

    private async Task<TicketStatus?> StatusInDb(string slug, Guid ticketId)
    {
        await using var scope = await DeskHubFixture.TenantScopeAsync(fixture.Factory.Services, slug);
        return await Db(scope).Tickets.Where(t => t.Id == ticketId).Select(t => (TicketStatus?)t.Status).SingleOrDefaultAsync();
    }
}
