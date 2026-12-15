using System.Net;
using System.Net.Http.Json;
using System.Text;
using DeskHub.Api.IntegrationTests.Infrastructure;
using DeskHub.Api.IntegrationTests.Tickets;
using DeskHub.Application.Features.Tickets;
using DeskHub.Application.Features.Views;

namespace DeskHub.Api.IntegrationTests.Authorization;

/// <summary>
/// Matriz de acceso por rol (§6): cada fila es rol + método + ruta + cuerpo y el código esperado. Las rutas
/// usan marcadores que el escenario compartido reemplaza por Ids reales.
/// </summary>
public sealed class RoleAccessTests(DeskHubFixture fixture)
{
    public static TheoryData<string, string, string, string?, HttpStatusCode> Matrix() => new()
    {
        // Sin token
        { "Anonymous", "GET", "/api/tickets", null, HttpStatusCode.Unauthorized },
        { "Anonymous", "GET", "/api/tickets/{ownTicket}", null, HttpStatusCode.Unauthorized },
        { "Anonymous", "GET", "/api/users", null, HttpStatusCode.Unauthorized },
        { "Anonymous", "GET", "/api/views", null, HttpStatusCode.Unauthorized },
        { "Anonymous", "GET", "/api/attachments/{internalAttachment}", null, HttpStatusCode.Unauthorized },

        // Customer
        { "Customer", "GET", "/api/tickets", null, HttpStatusCode.OK },
        { "Customer", "GET", "/api/tickets/{ownTicket}", null, HttpStatusCode.OK },
        { "Customer", "POST", "/api/tickets", """{"subject":"Nuevo","description":"Detalle"}""", HttpStatusCode.Created },
        { "Customer", "POST", "/api/tickets/{ownTicket}/comments", """{"body":"Gracias"}""", HttpStatusCode.Created },
        { "Customer", "GET", "/api/tickets/{otherTicket}", null, HttpStatusCode.NotFound },
        { "Customer", "POST", "/api/tickets/{otherTicket}/comments", """{"body":"Hola"}""", HttpStatusCode.NotFound },
        { "Customer", "PATCH", "/api/tickets/{ownTicket}", """{"priority":"Urgent"}""", HttpStatusCode.Forbidden },
        { "Customer", "POST", "/api/tickets/{ownTicket}/status", """{"status":"Resolved"}""", HttpStatusCode.Forbidden },
        { "Customer", "POST", "/api/tickets/{ownTicket}/assign", """{"auto":true}""", HttpStatusCode.Forbidden },
        { "Customer", "POST", "/api/tickets/{ownTicket}/comments", """{"body":"Nota","isInternal":true}""", HttpStatusCode.Forbidden },
        { "Customer", "GET", "/api/tickets/{ownTicket}/activity", null, HttpStatusCode.Forbidden },
        { "Customer", "GET", "/api/attachments/{internalAttachment}", null, HttpStatusCode.NotFound },
        { "Customer", "GET", "/api/attachments/{publicAttachment}", null, HttpStatusCode.OK },
        { "Customer", "GET", "/api/users", null, HttpStatusCode.Forbidden },
        { "Customer", "GET", "/api/users/lookup", null, HttpStatusCode.Forbidden },
        { "Customer", "GET", "/api/teams", null, HttpStatusCode.Forbidden },
        { "Customer", "GET", "/api/views", null, HttpStatusCode.Forbidden },
        { "Customer", "GET", "/api/settings", null, HttpStatusCode.Forbidden },
        { "Customer", "PUT", "/api/me/availability", """{"isAvailable":false}""", HttpStatusCode.Forbidden },

        // Agent
        { "Agent", "GET", "/api/tickets/{otherTicket}", null, HttpStatusCode.OK },
        { "Agent", "GET", "/api/tickets/{ownTicket}/activity", null, HttpStatusCode.OK },
        { "Agent", "GET", "/api/attachments/{internalAttachment}", null, HttpStatusCode.OK },
        { "Agent", "PATCH", "/api/tickets/{otherTicket}", """{"tags":["vip"]}""", HttpStatusCode.OK },
        { "Agent", "POST", "/api/tickets/{otherTicket}/comments", """{"body":"Nota","isInternal":true}""", HttpStatusCode.Created },
        { "Agent", "GET", "/api/teams", null, HttpStatusCode.OK },
        { "Agent", "GET", "/api/users/lookup?kind=customers", null, HttpStatusCode.OK },
        { "Agent", "POST", "/api/views", """{"name":"Mía"}""", HttpStatusCode.Created },
        { "Agent", "GET", "/api/users", null, HttpStatusCode.Forbidden },
        { "Agent", "POST", "/api/users", """{"email":"{unique}@test.local","fullName":"X","role":"Customer","password":"Usuario12345"}""", HttpStatusCode.Forbidden },
        { "Agent", "POST", "/api/teams", """{"name":"Nuevo equipo"}""", HttpStatusCode.Forbidden },
        { "Agent", "GET", "/api/settings", null, HttpStatusCode.Forbidden },
        { "Agent", "POST", "/api/views", """{"name":"Para todos","isShared":true}""", HttpStatusCode.Forbidden },
        { "Agent", "PUT", "/api/views/{sharedView}", """{"name":"Cambio"}""", HttpStatusCode.Forbidden },
        { "Agent", "PUT", "/api/views/{otherAgentView}", """{"name":"Cambio"}""", HttpStatusCode.NotFound },
        { "Agent", "DELETE", "/api/views/{otherAgentView}", null, HttpStatusCode.NotFound },

        // Admin
        { "Admin", "GET", "/api/users", null, HttpStatusCode.OK },
        { "Admin", "GET", "/api/settings", null, HttpStatusCode.OK },
        { "Admin", "POST", "/api/teams", """{"name":"Equipo {unique}"}""", HttpStatusCode.Created },
        { "Admin", "POST", "/api/views", """{"name":"Compartida","isShared":true}""", HttpStatusCode.Created },
        { "Admin", "POST", "/api/users", """{"email":"{unique}@test.local","fullName":"Nuevo Agente","role":"Agent","password":"Usuario12345"}""", HttpStatusCode.Created },
        { "Admin", "POST", "/api/users", """{"email":"{unique}@test.local","fullName":"Otro Admin","role":"Admin","password":"Usuario12345"}""", HttpStatusCode.Forbidden },
        { "Admin", "PATCH", "/api/users/{owner}", """{"fullName":"Cambio"}""", HttpStatusCode.Forbidden },
        { "Admin", "PATCH", "/api/users/{otherAdmin}", """{"isActive":false}""", HttpStatusCode.Forbidden },
        { "Admin", "PATCH", "/api/users/{admin}", """{"isActive":false}""", HttpStatusCode.UnprocessableEntity },

        // Owner
        { "Owner", "POST", "/api/users", """{"email":"{unique}@test.local","fullName":"Nuevo Admin","role":"Admin","password":"Usuario12345"}""", HttpStatusCode.Created },
        { "Owner", "POST", "/api/users", """{"email":"{unique}@test.local","fullName":"Otro Owner","role":"Owner","password":"Usuario12345"}""", HttpStatusCode.UnprocessableEntity },
        { "Owner", "PATCH", "/api/users/{owner}", """{"isActive":false}""", HttpStatusCode.UnprocessableEntity },
        { "Owner", "PATCH", "/api/users/{owner}", """{"role":"Admin"}""", HttpStatusCode.UnprocessableEntity },
        { "Owner", "PATCH", "/api/users/{otherAdmin}", """{"fullName":"Admin Renombrado"}""", HttpStatusCode.OK },
        { "Owner", "PUT", "/api/views/{sharedView}", """{"name":"Compartida del equipo"}""", HttpStatusCode.OK },
    };

    [Theory]
    [MemberData(nameof(Matrix))]
    public async Task Rol_Metodo_Ruta(string role, string method, string path, string? body, HttpStatusCode expected)
    {
        var s = await fixture.SharedScenarioAsync(nameof(RoleAccessTests), () => Scenario.CreateAsync(fixture));

        using var request = new HttpRequestMessage(new HttpMethod(method), s.Fill(path));
        if (body is not null)
        {
            request.Content = new StringContent(s.Fill(body), Encoding.UTF8, "application/json");
        }

        using var response = await s.Client(role).SendAsync(request);

        response.StatusCode.Should().Be(expected, await response.Content.ReadAsStringAsync());
    }

    /// <summary>
    /// Tenant Pro con Owner, dos Admins, dos Agents y dos Customers; tickets de cada cliente, una nota interna
    /// con adjunto, un adjunto público, una vista personal del segundo agente y una vista compartida.
    /// </summary>
    private sealed class Scenario
    {
        private readonly Dictionary<string, string> _values = [];
        private readonly Dictionary<string, HttpClient> _clients = [];

        public HttpClient Client(string role) => _clients[role];

        public string Fill(string text)
        {
            foreach (var (key, value) in _values)
            {
                text = text.Replace($"{{{key}}}", value, StringComparison.Ordinal);
            }

            return text.Replace("{unique}", Guid.NewGuid().ToString("N")[..12], StringComparison.Ordinal);
        }

        public static async Task<Scenario> CreateAsync(DeskHubFixture fixture)
        {
            var s = new Scenario();
            var tenant = await fixture.CreateTenantAsync();
            var admin = await fixture.CreateUserAsync(tenant, "Admin", "Ana Admin");
            var otherAdmin = await fixture.CreateUserAsync(tenant, "Admin", "Beto Admin");
            var agent = await fixture.CreateUserAsync(tenant, "Agent", "Laura Agente");
            var otherAgent = await fixture.CreateUserAsync(tenant, "Agent", "Pedro Agente");
            var customer = await fixture.CreateUserAsync(tenant, "Customer", "Carlos Cliente");
            var otherCustomer = await fixture.CreateUserAsync(tenant, "Customer", "Otra Clienta");

            s._clients["Anonymous"] = fixture.ClientFor(tenant.Slug);
            s._clients["Owner"] = await fixture.LoginAsync(tenant);
            s._clients["Admin"] = await fixture.LoginAsync(tenant, admin);
            s._clients["Agent"] = await fixture.LoginAsync(tenant, agent);
            s._clients["Customer"] = await fixture.LoginAsync(tenant, customer);
            using var otherAgentClient = await fixture.LoginAsync(tenant, otherAgent);
            using var otherCustomerClient = await fixture.LoginAsync(tenant, otherCustomer);

            var own = await TicketScenario.CreateTicketAsync(s._clients["Customer"], new { subject = "Propio", description = "x" });
            var other = await TicketScenario.CreateTicketAsync(otherCustomerClient, new { subject = "Ajeno", description = "x" });

            var note = await (await s._clients["Agent"].PostAsJsonAsync($"/api/tickets/{own.Id}/comments", new { body = "Interna", isInternal = true }))
                .ShouldBeAsync<CommentDto>(HttpStatusCode.Created);
            var internalAttachment = await UploadAsync(s._clients["Agent"], own.Id, note.Id);
            var publicAttachment = await UploadAsync(s._clients["Customer"], own.Id, commentId: null);

            var otherAgentView = await (await otherAgentClient.PostAsJsonAsync("/api/views", new { name = "De Pedro" }))
                .ShouldBeAsync<SavedViewDto>(HttpStatusCode.Created);
            var sharedView = await (await s._clients["Owner"].PostAsJsonAsync("/api/views", new { name = "Del equipo", isShared = true }))
                .ShouldBeAsync<SavedViewDto>(HttpStatusCode.Created);

            var ownerId = (await (await s._clients["Owner"].GetAsync("/api/me")).ShouldBeAsync<System.Text.Json.JsonElement>(HttpStatusCode.OK))
                .GetProperty("id").GetGuid();

            s._values["ownTicket"] = own.Id.ToString();
            s._values["otherTicket"] = other.Id.ToString();
            s._values["internalAttachment"] = internalAttachment.ToString();
            s._values["publicAttachment"] = publicAttachment.ToString();
            s._values["otherAgentView"] = otherAgentView.Id.ToString();
            s._values["sharedView"] = sharedView.Id.ToString();
            s._values["owner"] = ownerId.ToString();
            s._values["admin"] = admin.Id.ToString();
            s._values["otherAdmin"] = otherAdmin.Id.ToString();
            return s;
        }

        private static async Task<Guid> UploadAsync(HttpClient client, Guid ticketId, Guid? commentId)
        {
            using var form = new MultipartFormDataContent { { new ByteArrayContent(Encoding.UTF8.GetBytes("log")), "file", "a.txt" } };
            if (commentId is { } id)
            {
                form.Add(new StringContent(id.ToString()), "commentId");
            }

            var dto = await (await client.PostAsync($"/api/tickets/{ticketId}/attachments", form)).ShouldBeAsync<AttachmentDto>(HttpStatusCode.Created);
            return dto.Id;
        }
    }
}
