using DeskHub.Domain.Common;

namespace DeskHub.Domain.Teams;

/// <summary>Equipo de agentes. Si no tiene política SLA propia, usa la del tenant.</summary>
public sealed class Team : Entity
{
    public const int NameMaxLength = 100;
    public const int DescriptionMaxLength = 500;
    public const string DefaultName = "Soporte";

    private readonly List<TeamMember> _members = [];

    private Team()
    {
    }

    public string Name { get; private set; } = null!;

    public string? Description { get; private set; }

    /// <summary>Asigna los tickets nuevos por round-robin, si el plan lo permite.</summary>
    public bool AutoAssign { get; private set; }

    public Guid? SlaPolicyId { get; private set; }

    public IReadOnlyCollection<TeamMember> Members => _members;

    public static Team Create(string name, string? description = null, bool autoAssign = false)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        return new Team { Name = name.Trim(), Description = Clean(description), AutoAssign = autoAssign };
    }

    public void Update(string name, string? description, bool autoAssign)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        Name = name.Trim();
        Description = Clean(description);
        AutoAssign = autoAssign;
    }

    /// <summary>Quita al usuario del equipo. Devuelve false si no era miembro.</summary>
    public bool RemoveMember(Guid userId) => _members.RemoveAll(m => m.UserId == userId) > 0;

    private static string? Clean(string? description) =>
        string.IsNullOrWhiteSpace(description) ? null : description.Trim();

    public void AddMember(Guid userId)
    {
        if (_members.Exists(m => m.UserId == userId))
        {
            throw new DomainException("El usuario ya pertenece al equipo.");
        }

        _members.Add(TeamMember.Create(Id, userId));
    }
}

/// <summary>Miembro de un equipo. <see cref="LastAssignedAt"/> es la base del round-robin.</summary>
public sealed class TeamMember
{
    private TeamMember()
    {
    }

    public Guid TeamId { get; private set; }

    public Guid UserId { get; private set; }

    public bool IsAvailable { get; private set; }

    public DateTimeOffset? LastAssignedAt { get; private set; }

    /// <summary>Concurrencia optimista: dos asignaciones simultáneas no eligen al mismo agente.</summary>
    public byte[] RowVersion { get; private set; } = [];

    internal static TeamMember Create(Guid teamId, Guid userId) =>
        new() { TeamId = teamId, UserId = userId, IsAvailable = true };

    public void SetAvailability(bool isAvailable) => IsAvailable = isAvailable;

    public void RecordAssignment(DateTimeOffset now) => LastAssignedAt = now;
}
