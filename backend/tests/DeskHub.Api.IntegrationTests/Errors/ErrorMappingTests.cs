using Microsoft.AspNetCore.Http.Metadata;
using Microsoft.AspNetCore.Routing;
using System.Text.Json;
using DeskHub.Api.ErrorHandling;
using DeskHub.Api.IntegrationTests.Infrastructure;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;

namespace DeskHub.Api.IntegrationTests.Errors;

/// <summary>Mapeos del handler global que ningún flujo feliz recorre: concurrencia (409) y cuerpo demasiado grande (413).</summary>
public sealed class ErrorMappingTests(DeskHubFixture fixture)
{
    [Fact]
    public async Task ConflictoDeConcurrencia_Da409ConProblemDetails()
    {
        var (status, body) = await HandleAsync(new DbUpdateConcurrencyException("conflicto"));

        status.Should().Be(StatusCodes.Status409Conflict);
        body.GetProperty("title").GetString().Should().Be("Conflicto de edición");
        body.GetProperty("detail").GetString().Should().Be("Otra persona modificó este recurso al mismo tiempo. Recárguelo e intente de nuevo.");
    }

    [Fact]
    public void SubidaDeAdjuntos_DeclaraElLimiteDeTamano()
    {
        // Kestrel aplica el límite (TestServer no lo hace): se verifica que el endpoint lo declare.
        var endpoint = fixture.Factory.Services.GetRequiredService<EndpointDataSource>().Endpoints.OfType<RouteEndpoint>()
            .Single(e => e.RoutePattern.RawText == "/api/tickets/{id:guid}/attachments");

        endpoint.Metadata.GetMetadata<IRequestSizeLimitMetadata>()!.MaxRequestBodySize.Should().Be((10 * 1024 * 1024) + (64 * 1024));
    }

    [Fact]
    public async Task CuerpoDemasiadoGrande_Da413ConProblemDetails()
    {
        var (status, body) = await HandleAsync(new BadHttpRequestException("Request body too large.", StatusCodes.Status413PayloadTooLarge));

        status.Should().Be(StatusCodes.Status413PayloadTooLarge);
        body.GetProperty("title").GetString().Should().Be("Solicitud demasiado grande");
    }

    /// <summary>Pasa la excepción por el handler global con los servicios reales de la API (ProblemDetails incluido).</summary>
    private async Task<(int Status, JsonElement Body)> HandleAsync(Exception exception)
    {
        await using var scope = fixture.Factory.Services.CreateAsyncScope();
        var context = new DefaultHttpContext { RequestServices = scope.ServiceProvider };
        context.Request.Headers.Accept = "application/json";
        context.Response.Body = new MemoryStream();
        var handler = new GlobalExceptionHandler(
            scope.ServiceProvider.GetRequiredService<IProblemDetailsService>(), NullLogger<GlobalExceptionHandler>.Instance);

        (await handler.TryHandleAsync(context, exception, CancellationToken.None)).Should().BeTrue();

        context.Response.Body.Position = 0;
        return (context.Response.StatusCode, await JsonSerializer.DeserializeAsync<JsonElement>(context.Response.Body));
    }
}
