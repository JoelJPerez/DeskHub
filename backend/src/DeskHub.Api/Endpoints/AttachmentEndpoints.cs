using DeskHub.Api.Authorization;
using DeskHub.Application.Abstractions;
using DeskHub.Application.Features.Tickets;
using DeskHub.Domain.Users;
using Mediator;
using Microsoft.AspNetCore.Mvc;

namespace DeskHub.Api.Endpoints;

/// <summary>Adjuntos: subida multipart al ticket y descarga autorizada.</summary>
public static class AttachmentEndpoints
{
    // Margen para los encabezados multipart por encima del tamaño máximo del archivo.
    private const long MultipartOverhead = 64 * 1024;

    public static IEndpointRouteBuilder MapAttachmentEndpoints(this IEndpointRouteBuilder app)
    {
        var maxBytes = app.ServiceProvider.GetRequiredService<StorageOptions>().MaxFileSizeBytes;

        app.MapPost("/api/tickets/{id:guid}/attachments", async (Guid id, IFormFile file, [FromForm] Guid? commentId, ISender sender, CancellationToken ct) =>
            {
                await using var content = file.OpenReadStream();
                var attachment = await sender.Send(new UploadAttachmentCommand(id, commentId, file.FileName, file.Length, content), ct);
                return TypedResults.Created($"/api/attachments/{attachment.Id}", attachment);
            })
            .RequirePermission(Permissions.Comments.Public)
            .DisableAntiforgery() // API con JWT en el header: no hay cookie de sesión que un formulario ajeno pueda usar.
            .WithMetadata(new RequestSizeLimitAttribute(maxBytes + MultipartOverhead))
            .WithTags("Tickets")
            .WithName("UploadAttachment")
            .WithSummary("Adjunta un archivo al ticket (multipart/form-data)")
            .WithDescription(
                "Campo 'file' y, opcional, 'commentId'. Hasta 10 MB. Tipos: imágenes (png, jpg, gif, webp), pdf, txt/csv/log, " +
                "documentos de Office (docx, xlsx, pptx) y zip. Se verifica la firma del contenido.")
            .ProducesValidationProblem()
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status413PayloadTooLarge)
            .ProducesProblem(StatusCodes.Status422UnprocessableEntity);

        app.MapGet("/api/attachments/{id:guid}", async (Guid id, HttpContext http, ISender sender, CancellationToken ct) =>
            {
                var file = await sender.Send(new DownloadAttachmentQuery(id), ct);
                http.Response.Headers.XContentTypeOptions = "nosniff";

                // fileDownloadName → Content-Disposition: attachment, con filename* (UTF-8) para nombres no ASCII.
                return TypedResults.File(file.Content, file.ContentType, file.FileName);
            })
            .RequirePermission(Permissions.Tickets.ViewOwn)
            .WithTags("Tickets")
            .WithName("DownloadAttachment")
            .WithSummary("Descarga un adjunto")
            .ProducesProblem(StatusCodes.Status404NotFound);

        return app;
    }
}
