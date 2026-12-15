using DeskHub.Application.Abstractions;
using DeskHub.Application.Common;
using DeskHub.Domain.Common;
using DeskHub.Domain.Tickets;
using FluentValidation;
using FluentValidation.Results;
using Mediator;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace DeskHub.Application.Features.Tickets;

// ---------- Subida ----------

/// <summary>
/// Adjunta un archivo al ticket (opcionalmente, a uno de sus comentarios). El tipo sale de la lista blanca
/// por extensión y se verifica con la firma del contenido; el content type del cliente se ignora.
/// </summary>
public sealed record UploadAttachmentCommand(Guid TicketId, Guid? CommentId, string FileName, long Length, Stream Content) : ICommand<AttachmentDto>;

public sealed class UploadAttachmentValidator : AbstractValidator<UploadAttachmentCommand>
{
    public UploadAttachmentValidator(StorageOptions storage)
    {
        ArgumentNullException.ThrowIfNull(storage);
        RuleFor(x => x.FileName).NotEmpty().OverridePropertyName("file").WithMessage("Adjunte un archivo.");
        RuleFor(x => x.Length)
            .GreaterThan(0).WithMessage("El archivo está vacío.")
            .LessThanOrEqualTo(storage.MaxFileSizeBytes)
            .WithMessage($"El archivo supera el tamaño máximo de {storage.MaxFileSizeMb} MB.")
            .OverridePropertyName("file");
    }
}

public sealed partial class UploadAttachmentHandler(
    ITenantDbContext db,
    TicketAccess access,
    IFileStorage storage,
    TimeProvider clock,
    ILogger<UploadAttachmentHandler> logger) : ICommandHandler<UploadAttachmentCommand, AttachmentDto>
{
    internal const string CommentNotFound = "El comentario indicado no existe en este ticket.";

    public async ValueTask<AttachmentDto> Handle(UploadAttachmentCommand command, CancellationToken cancellationToken)
    {
        // 1. Validar todo antes de escribir en el almacenamiento.
        var ticket = await access.FindAsync(command.TicketId, cancellationToken, includeComments: true);
        if (ticket.IsClosed)
        {
            throw new DomainException(Ticket.ClosedMessage);
        }

        if (command.CommentId is { } commentId)
        {
            // Una nota interna, para quien no la ve, no existe.
            var comment = ticket.Comments.FirstOrDefault(c => c.Id == commentId);
            if (comment is null || (comment.IsInternal && !access.SeesInternal))
            {
                throw new DomainException(CommentNotFound);
            }
        }

        var type = AttachmentRules.Resolve(command.FileName)
            ?? throw Invalid($"Tipo de archivo no permitido. Se aceptan: {string.Join(", ", AttachmentRules.AllowedExtensions)}.");

        var header = new byte[AttachmentRules.HeaderLength];
        var read = await command.Content.ReadAtLeastAsync(header, header.Length, throwOnEndOfStream: false, cancellationToken);
        if (!AttachmentRules.MatchesContent(type, header.AsSpan(0, read)))
        {
            throw Invalid("El contenido del archivo no corresponde a su extensión.");
        }

        if (!command.Content.CanSeek)
        {
            throw new InvalidOperationException("El contenido del adjunto debe permitir volver al inicio.");
        }

        command.Content.Position = 0;

        // El nombre de quien sube se lee antes: después del commit no debe quedar nada que pueda fallar
        // y disparar la compensación sobre un adjunto ya guardado.
        var uploader = await db.Users.AsNoTracking().Where(u => u.Id == access.UserId).Select(u => u.FullName).SingleAsync(cancellationToken);

        // 2. Escribir el archivo y guardar el registro. Si cualquiera de los dos falla (incluida la cancelación o
        // una escritura a medias), se borra el archivo y se relanza el error original.
        var now = clock.GetUtcNow();
        var key = $"{now:yyyy}/{now:MM}/{Guid.NewGuid():N}";
        Attachment attachment;
        try
        {
            await storage.SaveAsync(key, command.Content, cancellationToken);
            attachment = ticket.AddAttachment(
                command.CommentId, AttachmentRules.SanitizeFileName(command.FileName), type.ContentType, command.Length, key, access.UserId, now);
            await db.SaveChangesAsync(cancellationToken);
        }
        catch
        {
            await DeleteOrphanAsync(key);
            throw;
        }

        return new AttachmentDto(attachment.Id, attachment.CommentId, attachment.FileName, attachment.ContentType, attachment.SizeBytes,
                new UserRefDto(access.UserId, uploader), attachment.UploadedAt);
    }

    private async Task DeleteOrphanAsync(string key)
    {
        try
        {
            await storage.DeleteAsync(key, CancellationToken.None);
        }
#pragma warning disable CA1031 // El error original es el que importa; el borrado fallido solo se registra.
        catch (Exception ex)
#pragma warning restore CA1031
        {
            LogOrphan(logger, ex, key);
        }
    }

    private static ValidationException Invalid(string message) => new([new ValidationFailure("file", message)]);

    [LoggerMessage(Level = LogLevel.Error, Message = "No se pudo borrar el adjunto huérfano {Key}; queda pendiente de limpieza")]
    private static partial void LogOrphan(ILogger logger, Exception exception, string key);
}

// ---------- Descarga ----------

public sealed record AttachmentContent(string FileName, string ContentType, Stream Content);

/// <summary>Descarga un adjunto visible: del propio ticket para un cliente y nunca uno interno sin <c>comments.internal</c>.</summary>
public sealed record DownloadAttachmentQuery(Guid Id) : IQuery<AttachmentContent>;

public sealed class DownloadAttachmentHandler(ITenantDbContext db, TicketAccess access, IFileStorage storage)
    : IQueryHandler<DownloadAttachmentQuery, AttachmentContent>
{
    internal const string NotFound = "El adjunto no existe.";

    public async ValueTask<AttachmentContent> Handle(DownloadAttachmentQuery query, CancellationToken cancellationToken)
    {
        var visibleTickets = access.Visible(db.Tickets).Select(t => t.Id);
        var seesInternal = access.SeesInternal;
        var attachment = await db.Attachments.AsNoTracking()
            .Where(a => a.Id == query.Id && visibleTickets.Contains(a.TicketId))
            .Where(a => seesInternal || a.CommentId == null || !db.TicketComments.Any(c => c.Id == a.CommentId && c.IsInternal))
            .Select(a => new { a.FileName, a.ContentType, a.StorageKey })
            .FirstOrDefaultAsync(cancellationToken)
            ?? throw new NotFoundException(NotFound);

        var content = await storage.OpenReadAsync(attachment.StorageKey, cancellationToken)
            ?? throw new NotFoundException("El archivo del adjunto ya no está disponible.");
        return new AttachmentContent(attachment.FileName, attachment.ContentType, content);
    }
}
