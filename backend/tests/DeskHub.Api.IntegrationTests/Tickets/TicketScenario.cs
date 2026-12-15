using System.Net;
using System.Net.Http.Json;
using DeskHub.Api.IntegrationTests.Infrastructure;
using DeskHub.Application.Abstractions;
using DeskHub.Application.Common;
using DeskHub.Application.Features.Tickets;
using Microsoft.Extensions.DependencyInjection;

namespace DeskHub.Api.IntegrationTests.Tickets;

/// <summary>Un tenant con Owner, un agente y dos clientes, con sus clientes HTTP ya autenticados.</summary>
public sealed class TicketScenario : IAsyncDisposable
{
    private TicketScenario(DeskHubFixture fixture, TestTenant tenant)
    {
        Fixture = fixture;
        Tenant = tenant;
    }

    public DeskHubFixture Fixture { get; }

    public TestTenant Tenant { get; }

    public TestUser Agent { get; private set; } = null!;

    public TestUser Customer { get; private set; } = null!;

    public TestUser OtherCustomer { get; private set; } = null!;

    public HttpClient Owner { get; private set; } = null!;

    public HttpClient AgentClient { get; private set; } = null!;

    public HttpClient CustomerClient { get; private set; } = null!;

    public HttpClient OtherCustomerClient { get; private set; } = null!;

    public static async Task<TicketScenario> CreateAsync(DeskHubFixture fixture, string plan = "pro")
    {
        var scenario = new TicketScenario(fixture, await fixture.CreateTenantAsync(plan: plan));
        scenario.Agent = await fixture.CreateUserAsync(scenario.Tenant, "Agent", "Laura Agente");
        scenario.Customer = await fixture.CreateUserAsync(scenario.Tenant, "Customer", "Carlos Cliente");
        scenario.OtherCustomer = await fixture.CreateUserAsync(scenario.Tenant, "Customer", "Otra Clienta");
        scenario.Owner = await fixture.LoginAsync(scenario.Tenant);
        scenario.AgentClient = await fixture.LoginAsync(scenario.Tenant, scenario.Agent);
        scenario.CustomerClient = await fixture.LoginAsync(scenario.Tenant, scenario.Customer);
        scenario.OtherCustomerClient = await fixture.LoginAsync(scenario.Tenant, scenario.OtherCustomer);
        return scenario;
    }

    public static async Task<TicketDetailDto> CreateTicketAsync(HttpClient client, object body) =>
        await (await client.PostAsJsonAsync("/api/tickets", body)).ShouldBeAsync<TicketDetailDto>(HttpStatusCode.Created);

    public Task<TicketDetailDto> CustomerTicketAsync(string subject = "No puedo entrar", string description = "Error 500 al iniciar sesión") =>
        CreateTicketAsync(CustomerClient, new { subject, description });

    public static async Task<TicketDetailDto> GetAsync(HttpClient client, Guid id) =>
        await (await client.GetAsync($"/api/tickets/{id}")).ShouldBeAsync<TicketDetailDto>(HttpStatusCode.OK);

    public static async Task<PagedResult<TicketListItemDto>> ListAsync(HttpClient client, string query = "") =>
        await (await client.GetAsync($"/api/tickets{query}")).ShouldBeAsync<PagedResult<TicketListItemDto>>(HttpStatusCode.OK);

    public async Task<string> SchemaAsync()
    {
        await using var scope = Fixture.Factory.Services.CreateAsyncScope();
        return (await scope.ServiceProvider.GetRequiredService<ITenantStore>().FindBySlugAsync(Tenant.Slug))!.SchemaName;
    }

    public async ValueTask DisposeAsync()
    {
        Owner.Dispose();
        AgentClient.Dispose();
        CustomerClient.Dispose();
        OtherCustomerClient.Dispose();
        await Task.CompletedTask;
    }
}
