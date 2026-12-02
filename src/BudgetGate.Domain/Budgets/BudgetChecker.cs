namespace BudgetGate.Domain.Budgets;

/// <summary>The money a requisition asks for in one category.</summary>
public sealed record BudgetDemand(int CategoryId, decimal Amount);

/// <summary>What one budget can still give.</summary>
public sealed record BudgetSnapshot(int BudgetId, int CategoryId, decimal Available)
{
    public static BudgetSnapshot Of(Budget budget) => new(budget.Id, budget.CategoryId, budget.Available);
}

public sealed record BudgetCheckLine(int CategoryId, decimal Requested, int? BudgetId, decimal Available)
{
    public bool HasBudget => BudgetId is not null;

    /// <summary>The part of the request the budget cannot cover; all of it when there is no budget.</summary>
    public decimal Shortfall => Math.Max(Requested - Available, 0m);

    public bool IsCovered => HasBudget && Shortfall == 0m;
}

public sealed record BudgetCheckResult(IReadOnlyList<BudgetCheckLine> Lines)
{
    public bool Passes => Lines.Count > 0 && Lines.All(l => l.IsCovered);

    public decimal TotalRequested => Lines.Sum(l => l.Requested);

    public decimal TotalShortfall => Lines.Sum(l => l.Shortfall);

    public IReadOnlyList<int> CategoriesWithoutBudget => Lines.Where(l => !l.HasBudget).Select(l => l.CategoryId).ToList();

    public IReadOnlyList<int> CategoriesShort => Lines.Where(l => l.HasBudget && l.Shortfall > 0m).Select(l => l.CategoryId).ToList();
}

/// <summary>Compares what a requisition asks for, per category, with what the matching budgets have available.</summary>
public static class BudgetChecker
{
    public static BudgetCheckResult Check(IEnumerable<BudgetDemand> demands, IEnumerable<BudgetSnapshot> budgets)
    {
        var byCategory = budgets.ToDictionary(b => b.CategoryId);
        var lines = demands
            .GroupBy(d => d.CategoryId)
            .OrderBy(g => g.Key)
            .Select(g =>
            {
                var requested = g.Sum(d => d.Amount);
                return byCategory.TryGetValue(g.Key, out var budget)
                    ? new BudgetCheckLine(g.Key, requested, budget.BudgetId, Math.Max(budget.Available, 0m))
                    : new BudgetCheckLine(g.Key, requested, null, 0m);
            })
            .ToList();
        return new BudgetCheckResult(lines);
    }
}
