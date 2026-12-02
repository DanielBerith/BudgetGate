using BudgetGate.Domain.Common;

namespace BudgetGate.Domain.Budgets;

/// <summary>
/// The money one department may commit in one category during one financial year. Requisitions reserve
/// money when they are submitted, release it when they are rejected or cancelled, and turn it into spend
/// when they become orders. The version number stops two requests reserving the same money at once.
/// </summary>
public sealed class Budget : AggregateRoot
{
    public const string EntityName = "Budget";
    public const decimal MaxAmount = 1_000_000_000m;
    public const int DefaultWarningThresholdPercent = 80;

    private readonly List<BudgetMovement> _movements = [];

    private Budget()
    {
    }

    public Budget(int departmentId, int categoryId, int financialYear, decimal amount, int warningThresholdPercent, DateTimeOffset now)
    {
        DepartmentId = departmentId;
        CategoryId = categoryId;
        FinancialYear = financialYear;
        Amount = CheckAmount(amount);
        WarningThresholdPercent = Guard.Percentage(warningThresholdPercent, "Warning threshold");
        CreatedAt = now;
        Record(BudgetMovementKind.Allocated, Amount, null, "Budget allocated", now);
    }

    public int DepartmentId { get; private set; }

    public int CategoryId { get; private set; }

    public int FinancialYear { get; private set; }

    public decimal Amount { get; private set; }

    public decimal Reserved { get; private set; }

    public decimal Spent { get; private set; }

    public int WarningThresholdPercent { get; private set; }

    /// <summary>True while committed money is at or above the threshold; the warning is raised when this turns on.</summary>
    public bool ThresholdReached { get; private set; }

    public DateTimeOffset CreatedAt { get; private set; }

    public IReadOnlyList<BudgetMovement> Movements => _movements;

    public BudgetFigures Figures => new(Amount, Reserved, Spent);

    public decimal Available => Figures.Available;

    /// <summary>
    /// Changes the amount and the warning threshold while the financial year is open. The amount cannot drop
    /// below the money already committed.
    /// </summary>
    public void Revise(decimal amount, int warningThresholdPercent, int currentFinancialYear, DateTimeOffset now)
    {
        if (FinancialYear < currentFinancialYear)
        {
            throw new BusinessRuleException(
                "financial_year_ended",
                $"Financial year {FinancialYear} has ended; its budgets can no longer be changed.");
        }

        CheckAmount(amount);
        Guard.Percentage(warningThresholdPercent, "Warning threshold");
        if (amount < Figures.Committed)
        {
            throw new BusinessRuleException(
                "budget_below_committed",
                $"The budget cannot be set to {Money.Format(amount)}; {Money.Format(Figures.Committed)} is already reserved or spent.");
        }

        var change = amount - Amount;
        Amount = amount;
        WarningThresholdPercent = warningThresholdPercent;
        if (change != 0m)
        {
            Record(BudgetMovementKind.Revised, change, null, change > 0m ? "Budget increased" : "Budget reduced", now);
        }

        UpdateThreshold(now);
    }

    /// <summary>Holds money for a submitted requisition.</summary>
    public void Reserve(int requisitionId, decimal amount, DateTimeOffset now)
    {
        Guard.PositiveAmount(amount, "Reserved amount");
        if (amount > Available)
        {
            throw new BusinessRuleException(
                "insufficient_budget",
                $"{Money.Format(amount)} is needed but only {Money.Format(Available)} is available.");
        }

        Reserved += amount;
        Record(BudgetMovementKind.Reserved, amount, requisitionId, $"Reserved for requisition {requisitionId}", now);
        UpdateThreshold(now);
    }

    /// <summary>Gives back money held for a requisition that was rejected or cancelled.</summary>
    public void Release(int requisitionId, decimal amount, string reason, DateTimeOffset now)
    {
        Guard.PositiveAmount(amount, "Released amount");
        if (amount > Reserved)
        {
            throw new InvalidOperationException($"Cannot release {Money.Format(amount)}; only {Money.Format(Reserved)} is reserved.");
        }

        Reserved -= amount;
        Record(BudgetMovementKind.Released, amount, requisitionId, $"Released: requisition {requisitionId} {reason}", now);
        UpdateThreshold(now);
    }

    /// <summary>Turns money held for a requisition into spend when the requisition becomes an order.</summary>
    public void Spend(int requisitionId, decimal amount, DateTimeOffset now)
    {
        Guard.PositiveAmount(amount, "Spent amount");
        if (amount > Reserved)
        {
            throw new InvalidOperationException($"Cannot spend {Money.Format(amount)}; only {Money.Format(Reserved)} is reserved.");
        }

        Reserved -= amount;
        Spent += amount;
        Record(BudgetMovementKind.Spent, amount, requisitionId, $"Spent on the order for requisition {requisitionId}", now);
    }

    private static decimal CheckAmount(decimal amount)
    {
        Guard.NonNegativeAmount(amount, "Budget amount");
        if (amount > MaxAmount)
        {
            throw new BusinessRuleException("invalid_amount", $"Budget amount must be at most {Money.Format(MaxAmount)}.");
        }

        return amount;
    }

    private void Record(BudgetMovementKind kind, decimal amount, int? requisitionId, string description, DateTimeOffset now) =>
        _movements.Add(new BudgetMovement(kind, amount, requisitionId, description, Figures, now));

    private void UpdateThreshold(DateTimeOffset now)
    {
        var reached = Figures.HasReached(WarningThresholdPercent);
        if (reached && !ThresholdReached)
        {
            var (departmentId, categoryId, year, figures, threshold) =
                (DepartmentId, CategoryId, FinancialYear, Figures, WarningThresholdPercent);
            Raise(() => new BudgetThresholdReached(
                Id,
                departmentId,
                categoryId,
                year,
                figures.Amount,
                figures.Committed,
                figures.PercentUsed,
                threshold,
                now));
        }

        ThresholdReached = reached;
    }
}
