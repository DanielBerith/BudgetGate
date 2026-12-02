using BudgetGate.Domain.Common;

namespace BudgetGate.Domain.Budgets;

/// <summary>What a budget holds: the amount allocated, the money reserved by open requisitions and the money spent on orders.</summary>
public readonly record struct BudgetFigures(decimal Amount, decimal Reserved, decimal Spent)
{
    public static readonly BudgetFigures Zero = new(0m, 0m, 0m);

    public decimal Committed => Reserved + Spent;

    public decimal Available => Amount - Committed;

    /// <summary>Committed money as a share of the amount, with one decimal. A budget of zero with nothing committed is 0% used.</summary>
    public decimal PercentUsed => Amount == 0m
        ? (Committed > 0m ? 100m : 0m)
        : decimal.Round(Committed * 100m / Amount, 1, MidpointRounding.AwayFromZero);

    public bool HasReached(int thresholdPercent) =>
        Committed > 0m && Committed * 100m >= Amount * thresholdPercent;

    public static BudgetFigures operator +(BudgetFigures left, BudgetFigures right) =>
        new(left.Amount + right.Amount, left.Reserved + right.Reserved, left.Spent + right.Spent);

    public static BudgetFigures Sum(IEnumerable<BudgetFigures> figures) =>
        figures.Aggregate(Zero, (total, next) => total + next);

    public override string ToString() =>
        $"amount {Money.Format(Amount)}, reserved {Money.Format(Reserved)}, spent {Money.Format(Spent)}";
}
