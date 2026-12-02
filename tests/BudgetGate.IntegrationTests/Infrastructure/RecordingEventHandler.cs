using System.Collections.Concurrent;
using BudgetGate.Application.Abstractions;
using BudgetGate.Domain.Budgets;
using BudgetGate.Domain.Common;
using BudgetGate.Domain.Requisitions;

namespace BudgetGate.IntegrationTests.Infrastructure;

/// <summary>Stands in for the future event subscribers and remembers what was dispatched.</summary>
public sealed class RecordingEventHandler :
    IDomainEventHandler<BudgetThresholdReached>,
    IDomainEventHandler<RequisitionApproved>
{
    private readonly ConcurrentQueue<IDomainEvent> _events = new();

    public IReadOnlyList<T> Received<T>()
        where T : IDomainEvent =>
        _events.OfType<T>().ToList();

    public Task HandleAsync(BudgetThresholdReached domainEvent, CancellationToken cancellationToken) => Record(domainEvent);

    public Task HandleAsync(RequisitionApproved domainEvent, CancellationToken cancellationToken) => Record(domainEvent);

    private Task Record(IDomainEvent domainEvent)
    {
        _events.Enqueue(domainEvent);
        return Task.CompletedTask;
    }
}
