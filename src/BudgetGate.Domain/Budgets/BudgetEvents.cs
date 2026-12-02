using BudgetGate.Domain.Common;

namespace BudgetGate.Domain.Budgets;

/// <summary>Raised when the reserved and spent money of a budget reaches its warning threshold.</summary>
public sealed record BudgetThresholdReached(
    int BudgetId,
    int DepartmentId,
    int CategoryId,
    int FinancialYear,
    decimal Amount,
    decimal Committed,
    decimal PercentUsed,
    int ThresholdPercent,
    DateTimeOffset OccurredAt) : IDomainEvent;
