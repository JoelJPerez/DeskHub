using System.Net;
using System.Text.Json;
using DeskHub.Api.IntegrationTests.Infrastructure;

namespace DeskHub.Api.IntegrationTests.OpenApi;

public sealed class OpenApiTests(DeskHubFixture fixture)
{
    private static readonly string[] Sprint2Operations =
    [
        "POST /api/auth/register",
        "PUT /api/me/availability",
        "GET /api/tickets",
        "POST /api/tickets",
        "GET /api/tickets/{id}",
        "PATCH /api/tickets/{id}",
        "POST /api/tickets/{id}/status",
        "POST /api/tickets/{id}/assign",
        "POST /api/tickets/{id}/comments",
        "GET /api/tickets/{id}/activity",
        "POST /api/tickets/{id}/attachments",
        "GET /api/attachments/{id}",
        "GET /api/users",
        "POST /api/users",
        "PATCH /api/users/{id}",
        "GET /api/users/lookup",
        "GET /api/teams",
        "POST /api/teams",
        "PUT /api/teams/{id}",
        "DELETE /api/teams/{id}",
        "POST /api/teams/{id}/members",
        "DELETE /api/teams/{id}/members/{userId}",
        "GET /api/settings",
        "PUT /api/settings",
        "GET /api/views",
        "POST /api/views",
        "PUT /api/views/{id}",
        "DELETE /api/views/{id}",
    ];

    [Fact]
    public async Task Documento_IncluyeLosEndpointsDelSprint2_ConSummary()
    {
        using var client = fixture.PlatformClient();
        using var response = await client.GetAsync("/openapi/v1.json");
        response.StatusCode.Should().Be(HttpStatusCode.OK);
        using var document = JsonDocument.Parse(await response.Content.ReadAsStringAsync());

        var operations = new Dictionary<string, JsonElement>();
        foreach (var path in document.RootElement.GetProperty("paths").EnumerateObject())
        {
            foreach (var operation in path.Value.EnumerateObject().Where(o => o.Name != "parameters"))
            {
                operations[$"{operation.Name.ToUpperInvariant()} {path.Name}"] = operation.Value;
            }
        }

        operations.Keys.Should().Contain(Sprint2Operations);
        foreach (var key in Sprint2Operations)
        {
            operations[key].TryGetProperty("summary", out var summary).Should().BeTrue($"{key} debe tener summary");
            summary.GetString().Should().NotBeNullOrWhiteSpace();
        }

        operations["POST /api/tickets/{id}/attachments"].GetProperty("requestBody").GetProperty("content").TryGetProperty("multipart/form-data", out _)
            .Should().BeTrue("la subida de adjuntos se documenta como multipart");
    }
}
