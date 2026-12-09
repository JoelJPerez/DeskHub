using DeskHub.Domain.Common;

namespace DeskHub.Domain.Notifications;

public enum NotificationType
{
    TicketAssigned,
    CommentAdded,
    SlaAtRisk,
    SlaBreached,
}

/// <summary>Notificación de un usuario. Se persiste y además se emite en tiempo real.</summary>
public sealed class Notification : Entity
{
    public const int TitleMaxLength = 200;
    public const int BodyMaxLength = 1000;

    private Notification()
    {
    }

    public Guid RecipientId { get; private set; }

    public NotificationType Type { get; private set; }

    public Guid? TicketId { get; private set; }

    public string Title { get; private set; } = null!;

    public string Body { get; private set; } = null!;

    public DateTimeOffset CreatedAt { get; private set; }

    public DateTimeOffset? ReadAt { get; private set; }

    public static Notification Create(Guid recipientId, NotificationType type, Guid? ticketId, string title, string body, DateTimeOffset now) =>
        new() { RecipientId = recipientId, Type = type, TicketId = ticketId, Title = title, Body = body, CreatedAt = now };

    public void MarkAsRead(DateTimeOffset now) => ReadAt ??= now;
}
