using DeskHub.Domain.Common;
using DeskHub.Domain.Sla;

namespace DeskHub.Domain.Tickets;

/// <summary>
/// Ticket de soporte (raíz del agregado). El número legible (#1024) lo asigna
/// la secuencia <c>TicketNumbers</c> del schema del tenant.
/// </summary>
public sealed class Ticket : AggregateRoot
{
    public const int SubjectMaxLength = 200;
    public const int DescriptionMaxLength = 10_000;
    public const int MaxTags = 10;
    public const int TagMaxLength = 30;

    private readonly List<TicketComment> _comments = [];
    private readonly List<Attachment> _attachments = [];

    private Ticket()
    {
    }

    public long Number { get; private set; }

    public string Subject { get; private set; } = null!;

    public string Description { get; private set; } = null!;

    public TicketStatus Status { get; private set; }

    public TicketPriority Priority { get; private set; }

    public Guid RequesterId { get; private set; }

    public Guid? AssigneeId { get; private set; }

    public Guid? TeamId { get; private set; }

    public List<string> Tags { get; private set; } = [];

    public DateTimeOffset CreatedAt { get; private set; }

    public DateTimeOffset UpdatedAt { get; private set; }

    public DateTimeOffset? FirstRespondedAt { get; private set; }

    public DateTimeOffset? ResolvedAt { get; private set; }

    public DateTimeOffset? ClosedAt { get; private set; }

    public SlaTracking Sla { get; private set; } = new();

    public byte[] RowVersion { get; private set; } = [];

    public IReadOnlyCollection<TicketComment> Comments => _comments;

    public IReadOnlyCollection<Attachment> Attachments => _attachments;

    /// <summary>Crea un ticket. El cliente no elige la prioridad: entra como Normal.</summary>
    public static Ticket Create(string subject, string description, Guid requesterId, Guid? teamId, SlaPolicy slaPolicy, DateTimeOffset now)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(subject);
        ArgumentException.ThrowIfNullOrWhiteSpace(description);
        ArgumentNullException.ThrowIfNull(slaPolicy);

        var ticket = new Ticket
        {
            Subject = subject.Trim(),
            Description = description.Trim(),
            Status = TicketStatus.New,
            Priority = TicketPriority.Normal,
            RequesterId = requesterId,
            TeamId = teamId,
            CreatedAt = now,
            UpdatedAt = now,
        };

        ticket.Sla.Apply(slaPolicy, ticket.Priority, now);
        return ticket;
    }

    public void ChangeStatus(TicketStatus newStatus, DateTimeOffset now)
    {
        if (newStatus == Status)
        {
            return;
        }

        if (!TicketStateMachine.CanTransition(Status, newStatus))
        {
            throw new DomainException(
                $"No se puede pasar un ticket de '{TicketStateMachine.DisplayName(Status)}' a '{TicketStateMachine.DisplayName(newStatus)}'.");
        }

        Status = newStatus;
        UpdatedAt = now;

        switch (newStatus)
        {
            case TicketStatus.Resolved:
                ResolvedAt = now;
                break;
            case TicketStatus.Closed:
                ClosedAt = now;
                break;
            case TicketStatus.Open:
                ResolvedAt = null;
                break;
        }
    }
}
