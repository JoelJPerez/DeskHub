using System.Text.Json;
using DeskHub.Domain.Common;
using DeskHub.Domain.Tickets;

namespace DeskHub.Application.Features.Tickets;

/// <summary>
/// Convierte un evento de dominio en la entrada del timeline del ticket. Es una función pura: el
/// interceptor de EF la aplica antes del commit, así la actividad se guarda junto con el cambio.
/// </summary>
public static class TicketActivityMapper
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    /// <summary>La actividad del evento, o null si el evento no deja rastro en el timeline.</summary>
    public static TicketActivity? Map(IDomainEvent domainEvent) => domainEvent switch
    {
        TicketCreated e => Record(e, TicketActivityType.Created, new { subject = e.Ticket.Subject, priority = e.Ticket.Priority.ToString(), teamId = e.Ticket.TeamId }),
        TicketStatusChanged e => Record(e, TicketActivityType.StatusChanged, new { from = e.From.ToString(), to = e.To.ToString() }),
        TicketPriorityChanged e => Record(e, TicketActivityType.PriorityChanged, new { from = e.From.ToString(), to = e.To.ToString() }),
        TicketTeamChanged e => Record(e, TicketActivityType.TeamChanged, new { from = e.From, to = e.To }),
        TicketTagsChanged e => Record(e, TicketActivityType.TagsChanged, new { tags = e.Tags }),
        TicketAssigned e => Record(e, TicketActivityType.Assigned, new { from = e.From, to = e.To, automatic = e.Automatic }),
        TicketCommentAdded e => Record(e, TicketActivityType.CommentAdded, new { commentId = e.Comment.Id, isInternal = e.IsInternal }),
        TicketAttachmentAdded e => Record(e, TicketActivityType.AttachmentAdded,
            new { attachmentId = e.Attachment.Id, fileName = e.Attachment.FileName, isInternal = e.IsInternal }),
        _ => null,
    };

    private static TicketActivity Record(TicketEvent e, TicketActivityType type, object data) =>
        TicketActivity.Record(e.Ticket.Id, type, e.ActorId, JsonSerializer.Serialize(data, Json), e.OccurredAt);
}
