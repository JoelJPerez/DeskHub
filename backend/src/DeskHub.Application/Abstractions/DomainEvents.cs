using DeskHub.Domain.Common;
using Mediator;

namespace DeskHub.Application.Abstractions;

/// <summary>
/// Envoltorio con el que se publica un evento de dominio después del commit. El dominio no depende
/// de Mediator; los handlers distinguen el evento por su tipo (<c>notification.Event is TicketAssigned</c>).
/// Solo para efectos secundarios (tiempo real, notificaciones): la actividad del ticket ya se guardó
/// en el mismo <c>SaveChanges</c> que el cambio.
/// </summary>
public sealed record DomainEventNotification(IDomainEvent Event) : INotification;
