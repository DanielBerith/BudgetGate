using BudgetGate.Domain.Budgets;
using static BudgetGate.UnitTests.TestData;

namespace BudgetGate.UnitTests.Domain;

public class BudgetCheckerTests
{
    private static BudgetCheckResult Check(BudgetDemand[] demands, params BudgetSnapshot[] budgets) =>
        BudgetChecker.Check(demands, budgets);

    [Fact]
    public void Demand_within_the_available_money_passes()
    {
        var result = Check([new(Equipment, 400m)], new BudgetSnapshot(1, Equipment, 400m));

        Assert.True(result.Passes);
        Assert.Equal(new BudgetCheckLine(Equipment, 400m, 1, 400m), Assert.Single(result.Lines));
        Assert.Equal((400m, 0m), (result.TotalRequested, result.TotalShortfall));
    }

    [Fact]
    public void Shortfall_is_what_the_budget_cannot_cover()
    {
        var result = Check([new(Equipment, 1_250m)], new BudgetSnapshot(1, Equipment, 1_000m));

        var line = Assert.Single(result.Lines);
        Assert.Equal((250m, false, true), (line.Shortfall, line.IsCovered, line.HasBudget));
        Assert.False(result.Passes);
        Assert.Equal([Equipment], result.CategoriesShort);
    }

    [Fact]
    public void Category_without_a_budget_is_short_by_the_whole_amount()
    {
        var result = Check([new(Travel, 300m)]);

        var line = Assert.Single(result.Lines);
        Assert.Equal(((int?)null, 0m, 300m, false), (line.BudgetId, line.Available, line.Shortfall, line.HasBudget));
        Assert.Equal([Travel], result.CategoriesWithoutBudget);
        Assert.Empty(result.CategoriesShort);
    }

    [Fact]
    public void Demands_for_one_category_are_added_together_and_lines_follow_category_order()
    {
        var result = Check(
            [new(Travel, 100m), new(Equipment, 200m), new(Travel, 150m)],
            new BudgetSnapshot(1, Equipment, 1_000m),
            new BudgetSnapshot(2, Travel, 200m));

        Assert.Equal([(Equipment, 200m, 0m), (Travel, 250m, 50m)], result.Lines.Select(l => (l.CategoryId, l.Requested, l.Shortfall)));
        Assert.Equal((450m, 50m), (result.TotalRequested, result.TotalShortfall));
    }

    [Fact]
    public void One_short_category_fails_the_whole_check()
    {
        var result = Check(
            [new(Equipment, 100m), new(Travel, 100m)],
            new BudgetSnapshot(1, Equipment, 1_000m),
            new BudgetSnapshot(2, Travel, 99.99m));

        Assert.False(result.Passes);
        Assert.Equal([true, false], result.Lines.Select(l => l.IsCovered));
    }

    [Fact]
    public void Overdrawn_budget_counts_as_nothing_available()
    {
        var line = Assert.Single(Check([new(Equipment, 10m)], new BudgetSnapshot(1, Equipment, -50m)).Lines);

        Assert.Equal((0m, 10m), (line.Available, line.Shortfall));
    }

    [Fact]
    public void Nothing_asked_for_does_not_pass()
    {
        var result = Check([], new BudgetSnapshot(1, Equipment, 1_000m));

        Assert.Empty(result.Lines);
        Assert.False(result.Passes);
    }

    [Fact]
    public void Snapshot_takes_the_available_money_of_a_budget()
    {
        var budget = Budget(5, category: Travel, amount: 900m);
        budget.Reserve(1, 100m, Now);

        Assert.Equal(new BudgetSnapshot(5, Travel, 800m), BudgetSnapshot.Of(budget));
    }
}
