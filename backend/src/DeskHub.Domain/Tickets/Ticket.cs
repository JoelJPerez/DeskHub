using System.Text.RegularExpressions;
using DeskHub.Domain.Common;
using DeskHub.Domain.Sla;

namespace DeskHub.Domain.Tickets;

/// <summary>
/// Ticket de soporte (raíz del agregado). El número legible (#1024) lo asigna
/// la secuencia <c>TicketNumbers</c> del schema del tenant.
/// </summary>
public sealed partial class Ticket : AggregateRoot
{
    public const int SubjectMaxLength = 200;
    public const int DescriptionMaxLength = 10_000;
    public const int MaxTags = 10;
    public const int TagMaxLength = 30;
    public const string ClosedMessage = "El ticket está cerrado y no admite cambios.";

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

    public bool IsClosed => Status == TicketStatus.Closed;

    /// <summary>Crea un ticket. Entra como Nuevo y con prioridad Normal; el agente la cambia después.</summary>
    public static Ticket Create(
        string subject, string description, Guid requesterId, Guid? teamId, SlaPolicy slaPolicy, Guid? actorId, DateTimeOffset now)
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
        ticket.Raise(new TicketCreated(ticket, actorId, now));
        return ticket;
    }

    public void ChangeStatus(TicketStatus newStatus, Guid? actorId, DateTimeOffset now)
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

        var from = Status;
        Status = newStatus;
        UpdatedAt = now;

        switch (newStatus)
        {
            case TicketStatus.Pending:
                Sla.Pause(now);
                break;
            case TicketStatus.Resolved:
                ResolvedAt = now;

                // Resolver sin respuesta pública no "cumple" la primera respuesta: si ya venció, queda incumplida.
                if (FirstRespondedAt is null)
                {
                    Sla.RecordFirstResponse(now);
                }

                Sla.RecordResolution(now);
                Sla.Pause(now);
                break;
            case TicketStatus.Closed:
                ClosedAt = now;
                break;
            case TicketStatus.Open:
                ResolvedAt = null;
                Sla.Resume(now);
                break;
        }

        Raise(new TicketStatusChanged(this, actorId, now, from, newStatus));
    }

    /// <summary>Cambia la prioridad y recalcula los vencimientos del SLA desde la creación.</summary>
    public void ChangePriority(TicketPriority priority, SlaPolicy policy, Guid? actorId, DateTimeOffset now)
    {
        ArgumentNullException.ThrowIfNull(policy);
        EnsureNotClosed();
        if (priority == Priority)
        {
            return;
        }

        var from = Priority;
        Priority = priority;
        UpdatedAt = now;
        Sla.Apply(policy, Priority, CreatedAt);
        Raise(new TicketPriorityChanged(this, actorId, now, from, priority));
    }

    /// <summary>Mueve el ticket a otro equipo, con la política SLA de ese equipo.</summary>
    public void MoveToTeam(Guid? teamId, SlaPolicy policy, Guid? actorId, DateTimeOffset now)
    {
        ArgumentNullException.ThrowIfNull(policy);
        EnsureNotClosed();
        if (teamId == TeamId)
        {
            return;
        }

        var from = TeamId;
        TeamId = teamId;
        UpdatedAt = now;
        Sla.Apply(policy, Priority, CreatedAt);
        Raise(new TicketTeamChanged(this, actorId, now, from, teamId));
    }

    /// <summary>Reemplaza los tags. Se normalizan a minúsculas y sin duplicados.</summary>
    public void ReplaceTags(IEnumerable<string> tags, Guid? actorId, DateTimeOffset now)
    {
        ArgumentNullException.ThrowIfNull(tags);
        EnsureNotClosed();

        var normalized = NormalizeTags(tags);
        if (normalized.SequenceEqual(Tags, StringComparer.Ordinal))
        {
            return;
        }

        Tags = normalized;
        UpdatedAt = now;
        Raise(new TicketTagsChanged(this, actorId, now, normalized));
    }

    /// <summary>Asigna (o desasigna con null). Asignar un ticket Nuevo lo deja Abierto.</summary>
    public void Assign(Guid? assigneeId, Guid? actorId, bool automatic, DateTimeOffset now)
    {
        EnsureNotClosed();
        if (assigneeId == AssigneeId)
        {
            return;
        }

        var from = AssigneeId;
        AssigneeId = assigneeId;
        UpdatedAt = now;
        Raise(new TicketAssigned(this, actorId, now, from, assigneeId, automatic));

        if (assigneeId is not null && Status == TicketStatus.New)
        {
            ChangeStatus(TicketStatus.Open, actorId, now);
        }
    }

    /// <summary>
    /// Agrega un comentario. La primera respuesta pública de un agente (que no sea el solicitante)
    /// cuenta como primera respuesta del SLA; si el solicitante responde, el ticket vuelve a Abierto.
    /// Una nota interna no tiene efectos sobre el ticket.
    /// </summary>
    public TicketComment AddComment(Guid authorId, bool authorIsAgent, string body, bool isInternal, DateTimeOffset now)
    {
        EnsureNotClosed();
        if (isInternal && !authorIsAgent)
        {
            throw new DomainException("Solo los agentes pueden escribir notas internas.");
        }

        var comment = TicketComment.Create(Id, authorId, body, isInternal, now);
        _comments.Add(comment);
        UpdatedAt = now;
        Raise(new TicketCommentAdded(this, authorId, now, comment));

        if (isInternal)
        {
            return comment;
        }

        if (authorIsAgent && authorId != RequesterId)
        {
            if (FirstRespondedAt is null)
            {
                FirstRespondedAt = now;
                Sla.RecordFirstResponse(now);
            }

            if (Status == TicketStatus.New)
            {
                ChangeStatus(TicketStatus.Open, authorId, now);
            }
        }
        else if (authorId == RequesterId && Status is TicketStatus.Pending or TicketStatus.Resolved)
        {
            ChangeStatus(TicketStatus.Open, authorId, now);
        }

        return comment;
    }

    /// <summary>Registra un adjunto ya almacenado. Si pertenece a un comentario, hereda su visibilidad.</summary>
    public Attachment AddAttachment(
        Guid? commentId, string fileName, string contentType, long sizeBytes, string storageKey, Guid uploadedById, DateTimeOffset now)
    {
        EnsureNotClosed();

        TicketComment? comment = null;
        if (commentId is not null)
        {
            comment = _comments.Find(c => c.Id == commentId)
                ?? throw new DomainException("El comentario indicado no existe en este ticket.");
        }

        var attachment = Attachment.Create(Id, commentId, fileName, contentType, sizeBytes, storageKey, uploadedById, now);
        _attachments.Add(attachment);
        UpdatedAt = now;
        Raise(new TicketAttachmentAdded(this, uploadedById, now, attachment, comment?.IsInternal ?? false));
        return attachment;
    }

    /// <summary>Estado del SLA en un instante; la misma regla que <see cref="SlaStatusFilter"/> aplica en SQL.</summary>
    public SlaStatus SlaStatusAt(DateTimeOffset now) => SlaStatusFilter.Evaluate(this, now);

    public static List<string> NormalizeTags(IEnumerable<string> tags)
    {
        ArgumentNullException.ThrowIfNull(tags);

        var normalized = new List<string>();
        foreach (var raw in tags)
        {
            var tag = (raw ?? string.Empty).Trim().ToLowerInvariant();
            if (tag.Length == 0)
            {
                throw new DomainException("Los tags no pueden estar vacíos.");
            }

            if (tag.Length > TagMaxLength)
            {
                throw new DomainException($"Cada tag puede tener como máximo {TagMaxLength} caracteres.");
            }

            if (!TagPattern().IsMatch(tag))
            {
                throw new DomainException($"El tag '{tag}' solo puede tener letras, números, '-' y '_'.");
            }

            if (!normalized.Contains(tag, StringComparer.Ordinal))
            {
                normalized.Add(tag);
            }
        }

        if (normalized.Count > MaxTags)
        {
            throw new DomainException($"Un ticket puede tener como máximo {MaxTags} tags.");
        }

        return normalized;
    }

    private void EnsureNotClosed()
    {
        if (IsClosed)
        {
            throw new DomainException(ClosedMessage);
        }
    }

    [GeneratedRegex(@"^[\p{Ll}\p{Lo}\p{Nd}_-]+$", RegexOptions.CultureInvariant)]
    private static partial Regex TagPattern();
}
