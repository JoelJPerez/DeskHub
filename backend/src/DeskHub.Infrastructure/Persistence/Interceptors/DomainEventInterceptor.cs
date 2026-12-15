using System.Data.Common;
using DeskHub.Application.Abstractions;
using DeskHub.Application.Features.Tickets;
using DeskHub.Domain.Common;
using DeskHub.Infrastructure.MultiTenancy;
using Mediator;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace DeskHub.Infrastructure.Persistence.Interceptors;

/// <summary>
/// Eventos de dominio en dos fases.
/// <list type="number">
/// <item><b>Antes de guardar:</b> toma los eventos de las raíces de agregado y agrega al mismo
/// <c>SaveChanges</c> su <c>TicketActivity</c>: si la actividad no se puede guardar, el cambio tampoco.</item>
/// <item><b>Después del commit:</b> publica cada evento con Mediator, en un scope hijo del mismo tenant,
/// solo para efectos secundarios. Un error se registra y no se propaga: el cambio ya está confirmado.</item>
/// </list>
/// Sin transacción explícita publica al terminar el guardado; con una, en el commit. Un rollback o un
/// guardado fallido descartan los eventos pendientes.
/// </summary>
public sealed partial class DomainEventInterceptor(
    ITenantContext tenantContext,
    TenantScopeFactory scopes,
    ILogger<DomainEventInterceptor> logger) : SaveChangesInterceptor, IDbTransactionInterceptor
{
    private readonly List<IDomainEvent> _pending = [];
    private List<IDomainEvent> _currentSave = [];

    public override InterceptionResult<int> SavingChanges(DbContextEventData eventData, InterceptionResult<int> result)
    {
        ArgumentNullException.ThrowIfNull(eventData);
        Collect(eventData.Context);
        return result;
    }

    public override ValueTask<InterceptionResult<int>> SavingChangesAsync(
        DbContextEventData eventData, InterceptionResult<int> result, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(eventData);
        Collect(eventData.Context);
        return ValueTask.FromResult(result);
    }

    public override int SavedChanges(SaveChangesCompletedEventData eventData, int result)
    {
        ArgumentNullException.ThrowIfNull(eventData);
        if (eventData.Context?.Database.CurrentTransaction is null)
        {
            PublishPendingAsync().AsTask().GetAwaiter().GetResult();
        }

        return result;
    }

    public override async ValueTask<int> SavedChangesAsync(
        SaveChangesCompletedEventData eventData, int result, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(eventData);
        if (eventData.Context?.Database.CurrentTransaction is null)
        {
            await PublishPendingAsync();
        }

        return result;
    }

    public override void SaveChangesFailed(DbContextErrorEventData eventData) => DiscardCurrentSave();

    public override Task SaveChangesFailedAsync(DbContextErrorEventData eventData, CancellationToken cancellationToken = default)
    {
        DiscardCurrentSave();
        return Task.CompletedTask;
    }

    public void TransactionCommitted(DbTransaction transaction, TransactionEndEventData eventData) =>
        PublishPendingAsync().AsTask().GetAwaiter().GetResult();

    public async Task TransactionCommittedAsync(DbTransaction transaction, TransactionEndEventData eventData, CancellationToken cancellationToken = default) =>
        await PublishPendingAsync();

    public void TransactionRolledBack(DbTransaction transaction, TransactionEndEventData eventData) => _pending.Clear();

    public Task TransactionRolledBackAsync(DbTransaction transaction, TransactionEndEventData eventData, CancellationToken cancellationToken = default)
    {
        _pending.Clear();
        return Task.CompletedTask;
    }

    private void Collect(DbContext? context)
    {
        _currentSave = [];
        if (context is null)
        {
            return;
        }

        // EF detecta los cambios después de invocar al interceptor: sin esto, los comentarios y
        // adjuntos agregados por navegación todavía no tendrían Id.
        context.ChangeTracker.DetectChanges();

        var roots = context.ChangeTracker.Entries<AggregateRoot>()
            .Select(e => e.Entity)
            .Where(r => r.DomainEvents.Count > 0)
            .ToList();

        foreach (var root in roots)
        {
            var events = root.DomainEvents.ToList();
            root.ClearDomainEvents();

            foreach (var domainEvent in events)
            {
                if (TicketActivityMapper.Map(domainEvent) is { } activity)
                {
                    context.Add(activity);
                }

                _currentSave.Add(domainEvent);
            }
        }

        _pending.AddRange(_currentSave);
    }

    private void DiscardCurrentSave()
    {
        foreach (var domainEvent in _currentSave)
        {
            _pending.Remove(domainEvent);
        }

        _currentSave = [];
    }

    private async ValueTask PublishPendingAsync()
    {
        if (_pending.Count == 0)
        {
            return;
        }

        var events = _pending.ToList();
        _pending.Clear();
        _currentSave = [];
        var tenant = tenantContext.Tenant;

        foreach (var domainEvent in events)
        {
            try
            {
                // Scope hijo: un handler no ensucia el change tracker del request. El cambio ya está
                // confirmado, así que la cancelación del request no detiene los efectos secundarios.
                await using var scope = scopes.CreateScope(tenant);
                var publisher = scope.ServiceProvider.GetRequiredService<IPublisher>();
                await publisher.Publish(new DomainEventNotification(domainEvent), CancellationToken.None);
            }
#pragma warning disable CA1031 // Un efecto secundario fallido no puede romper un cambio ya confirmado.
            catch (Exception ex)
#pragma warning restore CA1031
            {
                LogPublishFailed(logger, ex, domainEvent.GetType().Name, tenant.Slug);
            }
        }
    }

    [LoggerMessage(Level = LogLevel.Error, Message = "Falló un efecto secundario del evento {EventType} en el tenant {Tenant}")]
    private static partial void LogPublishFailed(ILogger logger, Exception exception, string eventType, string tenant);
}
