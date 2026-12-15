using System.Collections.Concurrent;
using DeskHub.Application.Abstractions;
using Mediator;

namespace DeskHub.Api.IntegrationTests.Infrastructure;

/// <summary>Reemplaza a Mediator como <see cref="IPublisher"/>: registra lo publicado o falla a pedido.</summary>
public sealed class RecordingPublisher : IPublisher
{
    private readonly ConcurrentQueue<object> _published = new();

    /// <summary>Hace fallar cada publicación, como un handler post-commit roto.</summary>
    public bool Fail { get; set; }

    public int Attempts => _attempts;

    private int _attempts;

    public IReadOnlyList<DomainEventNotification> Published => [.. _published.OfType<DomainEventNotification>()];

    public ValueTask Publish<TNotification>(TNotification notification, CancellationToken cancellationToken = default)
        where TNotification : INotification => Publish((object)notification, cancellationToken);

    public ValueTask Publish(object notification, CancellationToken cancellationToken = default)
    {
        Interlocked.Increment(ref _attempts);
        if (Fail)
        {
            throw new InvalidOperationException("Handler post-commit roto (simulado).");
        }

        _published.Enqueue(notification);
        return ValueTask.CompletedTask;
    }
}
