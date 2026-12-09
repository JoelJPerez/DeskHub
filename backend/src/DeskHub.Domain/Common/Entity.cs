namespace DeskHub.Domain.Common;

/// <summary>
/// Base de las entidades. El Id lo genera EF Core al agregar la entidad
/// (Guid secuencial, óptimo para los índices de SQL Server).
/// </summary>
public abstract class Entity
{
    public Guid Id { get; protected set; }
}

/// <summary>Raíz de agregado: acumula eventos de dominio que se despachan después del commit.</summary>
public abstract class AggregateRoot : Entity
{
    private readonly List<IDomainEvent> _domainEvents = [];

    public IReadOnlyCollection<IDomainEvent> DomainEvents => _domainEvents;

    protected void Raise(IDomainEvent domainEvent) => _domainEvents.Add(domainEvent);

    public void ClearDomainEvents() => _domainEvents.Clear();
}

public interface IDomainEvent
{
    DateTimeOffset OccurredAt { get; }
}
