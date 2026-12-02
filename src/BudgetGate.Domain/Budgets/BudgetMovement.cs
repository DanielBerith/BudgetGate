using BudgetGate.Domain.Common;

namespace BudgetGate.Domain.Budgets;

public enum BudgetMovementKind
{
    Allocated,
    Revised,
    Reserved,
    Released,
    Spent,
}

/// <summary>One change to a budget, with the figures it left behind, so the history explains every balance.</summary>
public sealed class BudgetMovement : Entity
{
    public const int DescriptionMaxLength = 200;

    private BudgetMovement()
    {
    }

    internal BudgetMovement(BudgetMovementKind kind, decimal amount, int? requisitionId, string description, BudgetFigures after, DateTimeOffset occurredAt)
    {
        Kind = kind;
        Amount = amount;
        RequisitionId = requisitionId;
        Description = description;
        AmountAfter = after.Amount;
        ReservedAfter = after.Reserved;
        SpentAfter = after.Spent;
        OccurredAt = occurredAt;
    }

    public int BudgetId { get; private set; }

    public BudgetMovementKind Kind { get; private set; }

    /// <summary>The money moved: always positive, except for a revision that lowered the budget.</summary>
    public decimal Amount { get; private set; }

    public int? RequisitionId { get; private set; }

    public string Description { get; private set; } = string.Empty;

    public decimal AmountAfter { get; private set; }

    public decimal ReservedAfter { get; private set; }

    public decimal SpentAfter { get; private set; }

    public DateTimeOffset OccurredAt { get; private set; }

    public BudgetFigures FiguresAfter => new(AmountAfter, ReservedAfter, SpentAfter);
}
