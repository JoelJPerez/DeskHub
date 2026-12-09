namespace DeskHub.Domain.Tickets;

public enum TicketStatus
{
    New,
    Open,
    Pending,
    Resolved,
    Closed,
}

public enum TicketPriority
{
    Low,
    Normal,
    High,
    Urgent,
}

/// <summary>Tabla de transiciones permitidas del ciclo de vida del ticket.</summary>
public static class TicketStateMachine
{
    private static readonly Dictionary<TicketStatus, TicketStatus[]> Transitions = new()
    {
        [TicketStatus.New] = [TicketStatus.Open, TicketStatus.Pending, TicketStatus.Resolved],
        [TicketStatus.Open] = [TicketStatus.Pending, TicketStatus.Resolved],
        [TicketStatus.Pending] = [TicketStatus.Open, TicketStatus.Resolved],
        [TicketStatus.Resolved] = [TicketStatus.Open, TicketStatus.Closed],
        [TicketStatus.Closed] = [],
    };

    public static IReadOnlyList<TicketStatus> AllowedFrom(TicketStatus status) => Transitions[status];

    public static bool CanTransition(TicketStatus from, TicketStatus to) => Transitions[from].Contains(to);

    /// <summary>Nombre del estado en español para los mensajes.</summary>
    public static string DisplayName(TicketStatus status) => status switch
    {
        TicketStatus.New => "Nuevo",
        TicketStatus.Open => "Abierto",
        TicketStatus.Pending => "En espera",
        TicketStatus.Resolved => "Resuelto",
        TicketStatus.Closed => "Cerrado",
        _ => status.ToString(),
    };
}
