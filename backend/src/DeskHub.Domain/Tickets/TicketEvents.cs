using DeskHub.Domain.Common;

namespace DeskHub.Domain.Tickets;

/// <summary>
/// Base de los eventos del ticket. Llevan la entidad (no solo su Id): el Id de un comentario o adjunto
/// nuevo lo genera EF al detectarlo, y el número del ticket lo asigna la secuencia al guardar.
/// </summary>
public abstract record TicketEvent(Ticket Ticket, Guid? ActorId, DateTimeOffset OccurredAt) : IDomainEvent;

public sealed record TicketCreated(Ticket Ticket, Guid? ActorId, DateTimeOffset OccurredAt)
    : TicketEvent(Ticket, ActorId, OccurredAt);

public sealed record TicketStatusChanged(Ticket Ticket, Guid? ActorId, DateTimeOffset OccurredAt, TicketStatus From, TicketStatus To)
    : TicketEvent(Ticket, ActorId, OccurredAt);

public sealed record TicketPriorityChanged(Ticket Ticket, Guid? ActorId, DateTimeOffset OccurredAt, TicketPriority From, TicketPriority To)
    : TicketEvent(Ticket, ActorId, OccurredAt);

public sealed record TicketTeamChanged(Ticket Ticket, Guid? ActorId, DateTimeOffset OccurredAt, Guid? From, Guid? To)
    : TicketEvent(Ticket, ActorId, OccurredAt);

public sealed record TicketTagsChanged(Ticket Ticket, Guid? ActorId, DateTimeOffset OccurredAt, IReadOnlyList<string> Tags)
    : TicketEvent(Ticket, ActorId, OccurredAt);

/// <summary><paramref name="Automatic"/>: la asignación la hizo el round-robin, no una persona.</summary>
public sealed record TicketAssigned(Ticket Ticket, Guid? ActorId, DateTimeOffset OccurredAt, Guid? From, Guid? To, bool Automatic)
    : TicketEvent(Ticket, ActorId, OccurredAt);

public sealed record TicketCommentAdded(Ticket Ticket, Guid? ActorId, DateTimeOffset OccurredAt, TicketComment Comment)
    : TicketEvent(Ticket, ActorId, OccurredAt)
{
    public bool IsInternal => Comment.IsInternal;
}

/// <summary>Un adjunto de una nota interna es interno: los clientes no deben enterarse de él.</summary>
public sealed record TicketAttachmentAdded(Ticket Ticket, Guid? ActorId, DateTimeOffset OccurredAt, Attachment Attachment, bool IsInternal)
    : TicketEvent(Ticket, ActorId, OccurredAt);
