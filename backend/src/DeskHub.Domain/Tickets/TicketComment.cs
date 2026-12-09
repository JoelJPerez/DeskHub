using DeskHub.Domain.Common;

namespace DeskHub.Domain.Tickets;

/// <summary>Comentario de un ticket. Las notas internas solo las ven los roles de agente.</summary>
public sealed class TicketComment : Entity
{
    public const int BodyMaxLength = 10_000;

    private TicketComment()
    {
    }

    public Guid TicketId { get; private set; }

    public Guid AuthorId { get; private set; }

    public string Body { get; private set; } = null!;

    public bool IsInternal { get; private set; }

    public DateTimeOffset CreatedAt { get; private set; }

    public static TicketComment Create(Guid ticketId, Guid authorId, string body, bool isInternal, DateTimeOffset now)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(body);
        return new TicketComment
        {
            TicketId = ticketId,
            AuthorId = authorId,
            Body = body.Trim(),
            IsInternal = isInternal,
            CreatedAt = now,
        };
    }
}

/// <summary>Archivo adjunto. Hereda la visibilidad del comentario al que pertenece.</summary>
public sealed class Attachment : Entity
{
    public const int FileNameMaxLength = 255;
    public const int ContentTypeMaxLength = 100;
    public const int StorageKeyMaxLength = 400;

    private Attachment()
    {
    }

    public Guid TicketId { get; private set; }

    public Guid? CommentId { get; private set; }

    public string FileName { get; private set; } = null!;

    public string ContentType { get; private set; } = null!;

    public long SizeBytes { get; private set; }

    public string StorageKey { get; private set; } = null!;

    public Guid UploadedById { get; private set; }

    public DateTimeOffset UploadedAt { get; private set; }

    public static Attachment Create(
        Guid ticketId, Guid? commentId, string fileName, string contentType, long sizeBytes,
        string storageKey, Guid uploadedById, DateTimeOffset now) =>
        new()
        {
            TicketId = ticketId,
            CommentId = commentId,
            FileName = fileName,
            ContentType = contentType,
            SizeBytes = sizeBytes,
            StorageKey = storageKey,
            UploadedById = uploadedById,
            UploadedAt = now,
        };
}

public enum TicketActivityType
{
    Created,
    StatusChanged,
    PriorityChanged,
    Assigned,
    TeamChanged,
    TagsChanged,
    CommentAdded,
    AttachmentAdded,
    SlaAtRisk,
    SlaBreached,
}

/// <summary>Evento del timeline del ticket (auditoría). <see cref="Data"/> guarda el detalle en JSON.</summary>
public sealed class TicketActivity : Entity
{
    private TicketActivity()
    {
    }

    public Guid TicketId { get; private set; }

    public TicketActivityType Type { get; private set; }

    public Guid? ActorId { get; private set; }

    public string? Data { get; private set; }

    public DateTimeOffset OccurredAt { get; private set; }

    public static TicketActivity Record(Guid ticketId, TicketActivityType type, Guid? actorId, string? data, DateTimeOffset now) =>
        new() { TicketId = ticketId, Type = type, ActorId = actorId, Data = data, OccurredAt = now };
}
