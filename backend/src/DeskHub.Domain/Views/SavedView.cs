using DeskHub.Domain.Common;

namespace DeskHub.Domain.Views;

/// <summary>Vista guardada de la bandeja: personal (con dueño) o compartida con el equipo.</summary>
public sealed class SavedView : Entity
{
    public const int NameMaxLength = 100;

    private SavedView()
    {
    }

    public string Name { get; private set; } = null!;

    /// <summary>Dueño de una vista personal; null en una vista compartida.</summary>
    public Guid? OwnerId { get; private set; }

    public bool IsShared { get; private set; }

    /// <summary>Filtros de la bandeja serializados en JSON.</summary>
    public string Filters { get; private set; } = "{}";

    public string? Sort { get; private set; }

    public static SavedView CreatePersonal(Guid ownerId, string name, string filters, string? sort) =>
        new() { OwnerId = ownerId, Name = name.Trim(), Filters = filters, Sort = sort };

    public static SavedView CreateShared(string name, string filters, string? sort) =>
        new() { IsShared = true, Name = name.Trim(), Filters = filters, Sort = sort };

    public void Update(string name, string filters, string? sort)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        ArgumentException.ThrowIfNullOrWhiteSpace(filters);
        Name = name.Trim();
        Filters = filters;
        Sort = sort;
    }
}
