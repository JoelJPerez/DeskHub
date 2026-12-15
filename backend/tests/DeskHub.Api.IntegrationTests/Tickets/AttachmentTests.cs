using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text;
using DeskHub.Api.IntegrationTests.Infrastructure;
using DeskHub.Application.Abstractions;
using DeskHub.Application.Features.Tickets;
using DeskHub.Domain.Tickets;
using Microsoft.Data.SqlClient;
using Microsoft.Extensions.DependencyInjection;

namespace DeskHub.Api.IntegrationTests.Tickets;

public sealed class AttachmentTests(DeskHubFixture fixture)
{
    private static readonly byte[] Pdf = Encoding.ASCII.GetBytes("%PDF-1.7\n1 0 obj << >> endobj\n%%EOF");
    private static readonly byte[] Exe = [0x4D, 0x5A, 0x90, 0x00, 0x03, 0x00, 0x00, 0x00];

    [Fact]
    public async Task IdaYVuelta_LosBytesYLosHeadersCoinciden_YElArchivoQuedaEnLaCarpetaDelTenant()
    {
        await using var s = await TicketScenario.CreateAsync(fixture);
        var ticket = await s.CustomerTicketAsync();

        var attachment = await Upload(s.CustomerClient, ticket.Id, "Factura de diciembre ñ.pdf", Pdf).ShouldBeAsync<AttachmentDto>(HttpStatusCode.Created);

        attachment.ContentType.Should().Be("application/pdf");
        attachment.SizeBytes.Should().Be(Pdf.Length);
        attachment.UploadedBy.FullName.Should().Be("Carlos Cliente");

        using var download = await s.AgentClient.GetAsync($"/api/attachments/{attachment.Id}");
        download.StatusCode.Should().Be(HttpStatusCode.OK);
        (await download.Content.ReadAsByteArrayAsync()).Should().Equal(Pdf);
        download.Content.Headers.ContentType!.MediaType.Should().Be("application/pdf");
        download.Content.Headers.ContentDisposition!.DispositionType.Should().Be("attachment");
        download.Content.Headers.ContentDisposition.FileNameStar.Should().Be("Factura de diciembre ñ.pdf");
        download.Headers.GetValues("X-Content-Type-Options").Should().Equal("nosniff");

        Directory.GetFiles(await TenantFolderAsync(s), "*", SearchOption.AllDirectories).Should().ContainSingle();
        (await TicketScenario.GetAsync(s.CustomerClient, ticket.Id)).Attachments.Should().ContainSingle(a => a.Id == attachment.Id);
    }

    [Fact]
    public async Task TipoProhibido_FirmaFalsa_Vacio_OMuyGrande_Dan400()
    {
        await using var s = await TicketScenario.CreateAsync(fixture);
        var ticket = await s.CustomerTicketAsync();

        (await Upload(s.CustomerClient, ticket.Id, "virus.exe", Exe).ShouldBeProblemAsync(HttpStatusCode.BadRequest))
            .GetProperty("errors").GetProperty("file")[0].GetString().Should().StartWith("Tipo de archivo no permitido");
        await Upload(s.CustomerClient, ticket.Id, "dibujo.svg", Encoding.UTF8.GetBytes("<svg/>")).ShouldBeProblemAsync(HttpStatusCode.BadRequest);
        (await Upload(s.CustomerClient, ticket.Id, "factura.pdf", Exe).ShouldBeProblemAsync(HttpStatusCode.BadRequest))
            .GetProperty("errors").GetProperty("file")[0].GetString().Should().Be("El contenido del archivo no corresponde a su extensión.");
        await Upload(s.CustomerClient, ticket.Id, "vacio.txt", []).ShouldBeProblemAsync(HttpStatusCode.BadRequest);

        var big = new byte[(10 * 1024 * 1024) + 1];
        Pdf.CopyTo(big, 0);
        using var response = await Upload(s.CustomerClient, ticket.Id, "grande.pdf", big);
        (await response.ShouldBeProblemAsync(HttpStatusCode.BadRequest)).GetProperty("errors").GetProperty("file")[0].GetString()
            .Should().Be("El archivo supera el tamaño máximo de 10 MB.", "por debajo del límite del endpoint lo rechaza el validador");

        Directory.Exists(await TenantFolderAsync(s)).Should().BeFalse("ningún archivo rechazado llega al almacenamiento");
    }

    [Fact]
    public async Task AdjuntoDeUnaNotaInterna_ElAgenteLoDescarga_YElClienteRecibe404()
    {
        await using var s = await TicketScenario.CreateAsync(fixture);
        var ticket = await s.CustomerTicketAsync();
        var note = await (await s.AgentClient.PostAsJsonAsync($"/api/tickets/{ticket.Id}/comments", new { body = "Log del servidor", isInternal = true }))
            .ShouldBeAsync<CommentDto>(HttpStatusCode.Created);

        var attachment = await Upload(s.AgentClient, ticket.Id, "server.log", Encoding.UTF8.GetBytes("ERROR 500"), note.Id).ShouldBeAsync<AttachmentDto>(HttpStatusCode.Created);

        (await s.AgentClient.GetAsync($"/api/attachments/{attachment.Id}")).StatusCode.Should().Be(HttpStatusCode.OK);
        await (await s.CustomerClient.GetAsync($"/api/attachments/{attachment.Id}")).ShouldBeProblemAsync(HttpStatusCode.NotFound);
        (await TicketScenario.GetAsync(s.CustomerClient, ticket.Id)).Attachments.Should().BeEmpty();

        // Para el cliente, la nota interna no existe: tampoco puede adjuntarle archivos.
        await Upload(s.CustomerClient, ticket.Id, "a.txt", Encoding.UTF8.GetBytes("hola"), note.Id).ShouldBeProblemAsync(HttpStatusCode.UnprocessableEntity);
    }

    [Fact]
    public async Task TicketAjenoOCerrado_NoAdmiteAdjuntos()
    {
        await using var s = await TicketScenario.CreateAsync(fixture);
        var ticket = await s.CustomerTicketAsync();

        await Upload(s.OtherCustomerClient, ticket.Id, "a.pdf", Pdf).ShouldBeProblemAsync(HttpStatusCode.NotFound);

        foreach (var status in new[] { "Resolved", "Closed" })
        {
            (await s.AgentClient.PostAsJsonAsync($"/api/tickets/{ticket.Id}/status", new { status })).EnsureSuccessStatusCode();
        }

        (await Upload(s.CustomerClient, ticket.Id, "a.pdf", Pdf).ShouldBeProblemAsync(HttpStatusCode.UnprocessableEntity))
            .GetProperty("detail").GetString().Should().Be(Ticket.ClosedMessage);
    }

    [Fact]
    public async Task SiFallaElGuardado_SeBorraElArchivo_YNoQuedaNada()
    {
        await using var s = await TicketScenario.CreateAsync(fixture);
        var ticket = await s.CustomerTicketAsync();
        var schema = await s.SchemaAsync();
        await fixture.ExecuteAdminAsync($"""
            CREATE TRIGGER [{schema}].[TR_Attachments_Falla] ON [{schema}].[Attachments] AFTER INSERT AS
            THROW 50002, 'Adjunto rechazado (trigger de prueba).', 1;
            """);

        await Upload(s.CustomerClient, ticket.Id, "a.pdf", Pdf).ShouldBeProblemAsync(HttpStatusCode.InternalServerError);

        var folder = await TenantFolderAsync(s);
        (Directory.Exists(folder) ? Directory.GetFiles(folder, "*", SearchOption.AllDirectories) : []).Should().BeEmpty("el archivo escrito se compensó");
        await using var connection = await DeskHubFixture.OpenConnectionAsync(fixture.AdminConnectionString);
        (await CountAsync(connection, $"SELECT COUNT(*) FROM [{schema}].[Attachments]")).Should().Be(0);
        (await CountAsync(connection, $"SELECT COUNT(*) FROM [{schema}].[TicketActivities] WHERE [Type] = 'AttachmentAdded'")).Should().Be(0);
    }

    private static Task<HttpResponseMessage> Upload(HttpClient client, Guid ticketId, string fileName, byte[] bytes, Guid? commentId = null)
    {
        var form = new MultipartFormDataContent();
        var file = new ByteArrayContent(bytes);

        // El content type del cliente se ignora: se manda uno engañoso a propósito.
        file.Headers.ContentType = new MediaTypeHeaderValue("text/html");
        form.Add(file, "file", fileName);
        if (commentId is { } id)
        {
            form.Add(new StringContent(id.ToString()), "commentId");
        }

        return client.PostAsync($"/api/tickets/{ticketId}/attachments", form);
    }

    private async Task<string> TenantFolderAsync(TicketScenario s)
    {
        await using var scope = fixture.Factory.Services.CreateAsyncScope();
        var tenant = await scope.ServiceProvider.GetRequiredService<ITenantStore>().FindBySlugAsync(s.Tenant.Slug);
        return Path.Combine(fixture.Factory.AttachmentsPath, tenant!.Id.ToString("N"));
    }

    private static async Task<int> CountAsync(SqlConnection connection, string sql)
    {
        await using var command = connection.CreateCommand();
#pragma warning disable CA2100 // SQL de prueba con el nombre de schema del test.
        command.CommandText = sql;
#pragma warning restore CA2100
        return (int)(await command.ExecuteScalarAsync())!;
    }
}
