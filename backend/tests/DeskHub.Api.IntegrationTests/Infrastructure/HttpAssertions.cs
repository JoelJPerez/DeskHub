using System.Net;
using System.Text.Json;

namespace DeskHub.Api.IntegrationTests.Infrastructure;

public static class HttpAssertions
{
    /// <summary>Comprueba el código y devuelve el cuerpo ProblemDetails, con el cuerpo en el mensaje si falla.</summary>
    public static async Task<JsonElement> ShouldBeProblemAsync(this HttpResponseMessage response, HttpStatusCode status)
    {
        ArgumentNullException.ThrowIfNull(response);
        var body = await response.Content.ReadAsStringAsync();
        response.StatusCode.Should().Be(status, body);
        response.Content.Headers.ContentType?.MediaType.Should().Be("application/problem+json");
        return JsonElement.Parse(body);
    }

    /// <summary>Comprueba el código (con el cuerpo en el mensaje si falla) y deserializa la respuesta.</summary>
    public static async Task<T> ShouldBeAsync<T>(this HttpResponseMessage response, HttpStatusCode status)
    {
        ArgumentNullException.ThrowIfNull(response);
        var body = await response.Content.ReadAsStringAsync();
        response.StatusCode.Should().Be(status, body);
        return JsonSerializer.Deserialize<T>(body, JsonOptions)!;
    }

    public static async Task<JsonElement> ShouldBeProblemAsync(this Task<HttpResponseMessage> response, HttpStatusCode status)
    {
        ArgumentNullException.ThrowIfNull(response);
        using var message = await response;
        return await message.ShouldBeProblemAsync(status);
    }

    public static async Task<T> ShouldBeAsync<T>(this Task<HttpResponseMessage> response, HttpStatusCode status)
    {
        ArgumentNullException.ThrowIfNull(response);
        using var message = await response;
        return await message.ShouldBeAsync<T>(status);
    }

    public static readonly JsonSerializerOptions JsonOptions = CreateOptions();

    private static JsonSerializerOptions CreateOptions()
    {
        var options = new JsonSerializerOptions(JsonSerializerDefaults.Web);
        options.Converters.Add(new System.Text.Json.Serialization.JsonStringEnumConverter());
        return options;
    }
}
