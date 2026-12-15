using System.Net;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using DeskHub.Api.IntegrationTests.Infrastructure;
using DeskHub.Api.IntegrationTests.Tickets;
using DeskHub.Application.Abstractions;
using DeskHub.Application.Common;
using DeskHub.Application.Features.Teams;
using DeskHub.Application.Features.Tickets;
using DeskHub.Application.Features.Users;
using DeskHub.Application.Features.Views;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace DeskHub.Api.IntegrationTests.Isolation;

/// <summary>
/// Aislamiento a nivel de API (§4.8): dos tenants con datos equivalentes. Desde A, nada de B existe: ni en los
/// listados, ni por Id, ni como referencia en un cuerpo, ni en el almacenamiento de adjuntos.
/// </summary>
public sealed class ApiIsolationTests(DeskHubFixture fixture)
{
    [Fact]
    public async Task Listados_SoloMuestranDatosDelPropioTenant()
    {
        var (a, b) = await PairAsync();

        var ticketsA = await TicketScenario.ListAsync(a.Scenario.AgentClient);
        ticketsA.Items.Select(t => t.Subject).Should().BeEquivalentTo(["Ticket de A"]);
        ticketsA.Items.Select(t => t.Id).Should().NotContain(b.Ticket.Id);

        var usersA = await GetAsync<PagedResult<UserDto>>(a.Scenario.Owner, "/api/users?pageSize=100");
        usersA.Items.Select(u => u.Id).Should().NotIntersectWith(b.UserIds);

        var lookupA = await GetAsync<List<UserLookupDto>>(a.Scenario.AgentClient, "/api/users/lookup?kind=customers");
        lookupA.Select(u => u.Id).Should().NotIntersectWith(b.UserIds);

        var teamsA = await GetAsync<List<TeamDto>>(a.Scenario.AgentClient, "/api/teams");
        teamsA.Select(t => t.Id).Should().NotContain(b.Team.Id);
        teamsA.SelectMany(t => t.Members).Select(m => m.UserId).Should().NotIntersectWith(b.UserIds);

        var viewsA = await GetAsync<List<SavedViewDto>>(a.Scenario.AgentClient, "/api/views");
        viewsA.Select(v => v.Id).Should().NotContain(b.View.Id);
    }

    [Fact]
    public async Task IdsDeOtroTenant_Dan404_IgualQueUnIdInexistente()
    {
        var (a, b) = await PairAsync();
        var client = a.Scenario.AgentClient;
        var random = Guid.NewGuid();

        var requests = new (string Method, string Path, string? Body)[]
        {
            ("GET", "/api/tickets/{id}", null),
            ("PATCH", "/api/tickets/{id}", """{"priority":"High"}"""),
            ("POST", "/api/tickets/{id}/status", """{"status":"Pending"}"""),
            ("POST", "/api/tickets/{id}/assign", """{"assigneeId":null}"""),
            ("POST", "/api/tickets/{id}/comments", """{"body":"Hola"}"""),
            ("GET", "/api/tickets/{id}/activity", null),
        };

        foreach (var (method, path, body) in requests)
        {
            var foreign = await ProblemAsync(client, method, path.Replace("{id}", b.Ticket.Id.ToString(), StringComparison.Ordinal), body);
            var missing = await ProblemAsync(client, method, path.Replace("{id}", random.ToString(), StringComparison.Ordinal), body);
            foreign.Should().Be(missing, $"{method} {path} no debe distinguir un ticket de otro tenant de uno inexistente");
            foreign.Status.Should().Be(404);
        }

        (await UploadAsync(client, b.Ticket.Id)).StatusCode.Should().Be(HttpStatusCode.NotFound);
        (await ProblemAsync(client, "GET", $"/api/attachments/{b.Attachment}", null))
            .Should().Be(await ProblemAsync(client, "GET", $"/api/attachments/{random}", null));
        (await ProblemAsync(a.Scenario.Owner, "PATCH", $"/api/users/{b.Scenario.Agent.Id}", """{"fullName":"X"}"""))
            .Should().Be(await ProblemAsync(a.Scenario.Owner, "PATCH", $"/api/users/{random}", """{"fullName":"X"}"""));
        (await ProblemAsync(a.Scenario.Owner, "PUT", $"/api/teams/{b.Team.Id}", """{"name":"X"}"""))
            .Should().Be(await ProblemAsync(a.Scenario.Owner, "PUT", $"/api/teams/{random}", """{"name":"X"}"""));
        (await ProblemAsync(a.Scenario.AgentClient, "PUT", $"/api/views/{b.View.Id}", """{"name":"X"}"""))
            .Should().Be(await ProblemAsync(a.Scenario.AgentClient, "PUT", $"/api/views/{random}", """{"name":"X"}"""));
        (await ProblemAsync(a.Scenario.AgentClient, "GET", $"/api/tickets?viewId={b.View.Id}", null))
            .Should().Be(await ProblemAsync(a.Scenario.AgentClient, "GET", $"/api/tickets?viewId={random}", null));
    }

    [Fact]
    public async Task ReferenciasDeOtroTenantEnElCuerpo_DanElMismoErrorQueUnIdInexistente()
    {
        var (a, b) = await PairAsync();
        var client = a.Scenario.AgentClient;
        var ticket = a.Ticket.Id;
        var random = Guid.NewGuid().ToString();

        async Task Same(string method, string path, string bodyTemplate, string foreignId, HttpClient? actor = null)
        {
            var foreign = await ProblemAsync(actor ?? client, method, path, bodyTemplate.Replace("{ref}", foreignId, StringComparison.Ordinal));
            var missing = await ProblemAsync(actor ?? client, method, path, bodyTemplate.Replace("{ref}", random, StringComparison.Ordinal));
            foreign.Should().Be(missing, $"{method} {path} con {bodyTemplate}");
            foreign.Status.Should().Be(422);
        }

        await Same("PATCH", $"/api/tickets/{ticket}", """{"teamId":"{ref}"}""", b.Team.Id.ToString());
        await Same("POST", $"/api/tickets/{ticket}/assign", """{"assigneeId":"{ref}"}""", b.Scenario.Agent.Id.ToString());
        await Same("POST", "/api/tickets", """{"subject":"S","description":"D","requesterId":"{ref}"}""", b.Scenario.Customer.Id.ToString());
        await Same("POST", $"/api/tickets/{ticket}/attachments", "commentId={ref}", b.Comment.ToString());
        await Same("POST", $"/api/teams/{a.Team.Id}/members", """{"userId":"{ref}"}""", b.Scenario.Agent.Id.ToString(), a.Scenario.Owner);
    }

    [Fact]
    public async Task Numeracion_EsIndependientePorTenant()
    {
        await using var a = await TicketScenario.CreateAsync(fixture);
        await using var b = await TicketScenario.CreateAsync(fixture);

        var a1 = await a.CustomerTicketAsync("A1");
        var b1 = await b.CustomerTicketAsync("B1");
        var a2 = await a.CustomerTicketAsync("A2");

        (a1.Number, a2.Number, b1.Number).Should().Be((1L, 2L, 1L));
    }

    [Fact]
    public async Task Adjuntos_CadaTenantTieneSuCarpeta_YUnaClaveDeOtroNoExiste()
    {
        var (a, b) = await PairAsync();

        var keyOfA = await StorageKeyAsync(a.Scenario.Tenant.Slug, a.Attachment);
        var keyOfB = await StorageKeyAsync(b.Scenario.Tenant.Slug, b.Attachment);

        await using (var scopeA = await DeskHubFixture.TenantScopeAsync(fixture.Factory.Services, a.Scenario.Tenant.Slug))
        {
            var storageA = scopeA.ServiceProvider.GetRequiredService<IFileStorage>();
            await using (var own = await storageA.OpenReadAsync(keyOfA, CancellationToken.None))
            {
                own.Should().NotBeNull();
            }

            (await storageA.OpenReadAsync(keyOfB, CancellationToken.None)).Should().BeNull("la clave de B no existe en el almacenamiento de A");
        }

        await using var scopeB = await DeskHubFixture.TenantScopeAsync(fixture.Factory.Services, b.Scenario.Tenant.Slug);
        (await scopeB.ServiceProvider.GetRequiredService<IFileStorage>().OpenReadAsync(keyOfA, CancellationToken.None)).Should().BeNull();

        var folders = Directory.GetDirectories(fixture.Factory.AttachmentsPath).Select(Path.GetFileName).ToList();
        folders.Should().Contain([await TenantIdAsync(a.Scenario.Tenant.Slug), await TenantIdAsync(b.Scenario.Tenant.Slug)]);
    }

    private sealed record Side(TicketScenario Scenario, TicketDetailDto Ticket, Guid Comment, Guid Attachment, TeamDto Team, SavedViewDto View, Guid[] UserIds);

    private async Task<(Side A, Side B)> PairAsync() => (await SideAsync("A"), await SideAsync("B"));

    private async Task<Side> SideAsync(string name)
    {
        var s = await TicketScenario.CreateAsync(fixture);
        var ticket = await s.CustomerTicketAsync($"Ticket de {name}");
        var comment = await (await s.AgentClient.PostAsJsonAsync($"/api/tickets/{ticket.Id}/comments", new { body = "Respuesta" }))
            .ShouldBeAsync<CommentDto>(HttpStatusCode.Created);
        var attachment = await (await UploadAsync(s.CustomerClient, ticket.Id)).ShouldBeAsync<AttachmentDto>(HttpStatusCode.Created);
        var team = await (await s.Owner.PostAsJsonAsync("/api/teams", new { name = $"Equipo {name}" })).ShouldBeAsync<TeamDto>(HttpStatusCode.Created);
        (await s.Owner.PostAsJsonAsync($"/api/teams/{team.Id}/members", new { userId = s.Agent.Id })).EnsureSuccessStatusCode();
        var view = await (await s.AgentClient.PostAsJsonAsync("/api/views", new { name = $"Vista {name}" })).ShouldBeAsync<SavedViewDto>(HttpStatusCode.Created);
        var me = await GetAsync<JsonElement>(s.Owner, "/api/me");
        return new Side(s, ticket, comment.Id, attachment.Id, team, view, [s.Agent.Id, s.Customer.Id, s.OtherCustomer.Id, me.GetProperty("id").GetGuid()]);
    }

    private static async Task<T> GetAsync<T>(HttpClient client, string path) =>
        await (await client.GetAsync(path)).ShouldBeAsync<T>(HttpStatusCode.OK);

    private sealed record Problem(int Status, string? Title, string? Detail);

    /// <summary>Lo comparable de un ProblemDetails (sin traceId ni instance, que cambian en cada request).</summary>
    private static async Task<Problem> ProblemAsync(HttpClient client, string method, string path, string? body)
    {
        using var request = new HttpRequestMessage(new HttpMethod(method), path);
        if (body is not null && body.StartsWith("commentId=", StringComparison.Ordinal))
        {
            // Subida multipart con commentId de referencia.
            request.Content = new MultipartFormDataContent
            {
                { new ByteArrayContent(Encoding.UTF8.GetBytes("log")), "file", "a.txt" },
                { new StringContent(body["commentId=".Length..]), "commentId" },
            };
        }
        else if (body is not null)
        {
            request.Content = new StringContent(body, Encoding.UTF8, "application/json");
        }

        using var response = await client.SendAsync(request);
        var json = await response.Content.ReadFromJsonAsync<JsonElement>();
        return new Problem(
            (int)response.StatusCode,
            json.TryGetProperty("title", out var title) ? title.GetString() : null,
            json.TryGetProperty("detail", out var detail) ? detail.GetString() : null);
    }

    private static Task<HttpResponseMessage> UploadAsync(HttpClient client, Guid ticketId)
    {
        var form = new MultipartFormDataContent { { new ByteArrayContent(Encoding.UTF8.GetBytes("log de prueba")), "file", "a.txt" } };
        return client.PostAsync($"/api/tickets/{ticketId}/attachments", form);
    }

    private async Task<string> StorageKeyAsync(string slug, Guid attachmentId)
    {
        await using var scope = await DeskHubFixture.TenantScopeAsync(fixture.Factory.Services, slug);
        var db = scope.ServiceProvider.GetRequiredService<ITenantDbContext>();
        return await db.Attachments.Where(x => x.Id == attachmentId).Select(x => x.StorageKey).SingleAsync();
    }

    private async Task<string> TenantIdAsync(string slug)
    {
        await using var scope = fixture.Factory.Services.CreateAsyncScope();
        return (await scope.ServiceProvider.GetRequiredService<ITenantStore>().FindBySlugAsync(slug))!.Id.ToString("N");
    }
}
