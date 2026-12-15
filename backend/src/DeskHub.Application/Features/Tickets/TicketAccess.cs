using DeskHub.Application.Abstractions;
using DeskHub.Application.Common;
using DeskHub.Domain.Tickets;
using DeskHub.Domain.Users;
using Microsoft.EntityFrameworkCore;

namespace DeskHub.Application.Features.Tickets;

/// <summary>
/// Visibilidad por recurso, aplicada en la consulta: un cliente solo ve sus propios tickets y nadie sin
/// <c>comments.internal</c> ve notas ni adjuntos internos. Un ticket que no se ve no existe (404).
/// </summary>
public sealed class TicketAccess(ITenantDbContext db, ICurrentUser currentUser)
{
    public const string NotFoundMessage = "El ticket no existe.";

    public Guid UserId => currentUser.UserId;

    /// <summary>Ve todos los tickets y los campos de agente (equipo, tags, SLA, timeline).</summary>
    public bool IsAgent => currentUser.HasPermission(Permissions.Tickets.ViewAll);

    public bool SeesInternal => currentUser.HasPermission(Permissions.Comments.Internal);

    public IQueryable<Ticket> Visible(IQueryable<Ticket> tickets)
    {
        ArgumentNullException.ThrowIfNull(tickets);
        var userId = currentUser.UserId;
        return IsAgent ? tickets : tickets.Where(t => t.RequesterId == userId);
    }

    /// <summary>El ticket con seguimiento de cambios, o 404 si no existe o no es visible.</summary>
    public async Task<Ticket> FindAsync(Guid ticketId, CancellationToken cancellationToken, bool includeComments = false)
    {
        var query = Visible(db.Tickets);
        if (includeComments)
        {
            query = query.Include(t => t.Comments);
        }

        return await query.FirstOrDefaultAsync(t => t.Id == ticketId, cancellationToken)
            ?? throw new NotFoundException(NotFoundMessage);
    }
}
