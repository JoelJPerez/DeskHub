using DeskHub.Application.Abstractions;
using DeskHub.Domain.Tickets;
using Mediator;
using Microsoft.Extensions.Logging;

namespace DeskHub.Application.Features.Tickets;

/// <summary>
/// Primer consumidor post-commit: deja una traza de cada evento confirmado. El Sprint 3 agrega junto a
/// este el handler que difunde los cambios por SignalR.
/// </summary>
public sealed partial class DomainEventLogHandler(ILogger<DomainEventLogHandler> logger) : INotificationHandler<DomainEventNotification>
{
    public ValueTask Handle(DomainEventNotification notification, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(notification);

        if (notification.Event is TicketEvent ticketEvent)
        {
            LogTicketEvent(logger, ticketEvent.GetType().Name, ticketEvent.Ticket.Number, ticketEvent.ActorId);
        }

        return ValueTask.CompletedTask;
    }

    [LoggerMessage(Level = LogLevel.Debug, Message = "Evento {EventType} confirmado en el ticket #{Number} (actor {ActorId})")]
    private static partial void LogTicketEvent(ILogger logger, string eventType, long number, Guid? actorId);
}
