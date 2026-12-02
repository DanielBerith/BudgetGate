namespace BudgetGate.Domain.Common;

public interface IDomainEvent
{
    DateTimeOffset OccurredAt { get; }
}
