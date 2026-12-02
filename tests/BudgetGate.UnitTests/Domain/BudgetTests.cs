using BudgetGate.Domain.Budgets;
using BudgetGate.Domain.Common;
using static BudgetGate.UnitTests.TestData;

namespace BudgetGate.UnitTests.Domain;

public class BudgetTests
{
    private static BudgetThresholdReached[] Warnings(Budget budget) =>
        budget.DequeueDomainEvents().OfType<BudgetThresholdReached>().ToArray();

    [Fact]
    public void New_budget_records_the_allocation()
    {
        var budget = Budget(1, amount: 10_000m);

        var movement = Assert.Single(budget.Movements);
        Assert.Equal((BudgetMovementKind.Allocated, 10_000m, (int?)null, "Budget allocated"), (movement.Kind, movement.Amount, movement.RequisitionId, movement.Description));
        Assert.Equal(new BudgetFigures(10_000m, 0m, 0m), movement.FiguresAfter);
        Assert.Equal((10_000m, false), (budget.Available, budget.ThresholdReached));
    }

    [Fact]
    public void Budget_of_zero_is_allowed()
    {
        Assert.Equal(0m, Budget(1, amount: 0m).Available);
    }

    [Theory]
    [InlineData(-1, "Budget amount must be greater than zero.")]
    [InlineData(10.001, "Budget amount can have at most 2 decimals.")]
    [InlineData(1000000000.01, "Budget amount must be at most 1000000000.00.")]
    public void Amount_is_checked(decimal amount, string message)
    {
        var exception = Assert.Throws<BusinessRuleException>(() => Budget(1, amount: amount));

        Assert.Equal(("invalid_amount", message), (exception.Code, exception.Message));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(101)]
    public void Threshold_is_a_percentage(int threshold)
    {
        Assert.Equal("invalid_percentage", Assert.Throws<BusinessRuleException>(() => Budget(1, threshold: threshold)).Code);
    }

    [Fact]
    public void Reserving_holds_money_and_records_the_requisition()
    {
        var budget = Budget(1);

        budget.Reserve(7, 2_500m, Now);

        Assert.Equal(new BudgetFigures(10_000m, 2_500m, 0m), budget.Figures);
        var movement = budget.Movements[^1];
        Assert.Equal((BudgetMovementKind.Reserved, 2_500m, (int?)7, "Reserved for requisition 7", 7_500m), (movement.Kind, movement.Amount, movement.RequisitionId, movement.Description, movement.FiguresAfter.Available));
    }

    [Fact]
    public void All_the_available_money_can_be_reserved()
    {
        var budget = Budget(1, amount: 500m);

        budget.Reserve(7, 500m, Now);

        Assert.Equal(0m, budget.Available);
    }

    [Fact]
    public void Reserving_more_than_is_available_changes_nothing()
    {
        var budget = Budget(1, amount: 1_000m);
        budget.Reserve(7, 500m, Now);

        var exception = Assert.Throws<BusinessRuleException>(() => budget.Reserve(8, 600m, Now));

        Assert.Equal(("insufficient_budget", "600.00 is needed but only 500.00 is available."), (exception.Code, exception.Message));
        Assert.Equal((500m, 2), (budget.Reserved, budget.Movements.Count));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-5)]
    public void Reserved_amount_must_be_positive(decimal amount)
    {
        Assert.Equal("invalid_amount", Assert.Throws<BusinessRuleException>(() => Budget(1).Reserve(7, amount, Now)).Code);
    }

    [Fact]
    public void Releasing_gives_the_money_back()
    {
        var budget = Budget(1);
        budget.Reserve(7, 2_500m, Now);

        budget.Release(7, 2_500m, "cancelled", Now);

        Assert.Equal(new BudgetFigures(10_000m, 0m, 0m), budget.Figures);
        Assert.Equal((BudgetMovementKind.Released, "Released: requisition 7 cancelled"), (budget.Movements[^1].Kind, budget.Movements[^1].Description));
    }

    [Fact]
    public void Cannot_release_more_than_is_reserved()
    {
        var budget = Budget(1);
        budget.Reserve(7, 100m, Now);

        Assert.Throws<InvalidOperationException>(() => budget.Release(7, 100.01m, "rejected", Now));
    }

    [Fact]
    public void Spending_turns_reserved_money_into_spend()
    {
        var budget = Budget(1);
        budget.Reserve(7, 2_500m, Now);

        budget.Spend(7, 2_500m, Now);

        Assert.Equal(new BudgetFigures(10_000m, 0m, 2_500m), budget.Figures);
        Assert.Equal(7_500m, budget.Available);
        Assert.Equal("Spent on the order for requisition 7", budget.Movements[^1].Description);
    }

    [Fact]
    public void Cannot_spend_money_that_was_not_reserved()
    {
        Assert.Throws<InvalidOperationException>(() => Budget(1).Spend(7, 1m, Now));
    }

    [Fact]
    public void Reaching_the_threshold_raises_a_warning_once()
    {
        var budget = Budget(1, amount: 10_000m, threshold: 80);

        budget.Reserve(7, 7_000m, Now);
        Assert.Empty(Warnings(budget));
        budget.Reserve(8, 1_000m, Now);
        budget.Reserve(9, 500m, Now);

        var warning = Assert.Single(Warnings(budget));
        Assert.Equal(new BudgetThresholdReached(1, Operations, Equipment, Year, 10_000m, 8_000m, 80m, 80, Now), warning);
        Assert.True(budget.ThresholdReached);
    }

    [Fact]
    public void Falling_back_below_the_threshold_allows_a_new_warning()
    {
        var budget = Budget(1, amount: 1_000m, threshold: 50);
        budget.Reserve(7, 600m, Now);
        budget.Release(7, 600m, "rejected", Now);
        Assert.False(budget.ThresholdReached);

        budget.Reserve(8, 700m, Now);

        Assert.Equal([60m, 70m], Warnings(budget).Select(w => w.PercentUsed));
    }

    [Fact]
    public void Ordering_does_not_raise_a_new_warning()
    {
        var budget = Budget(1, amount: 1_000m, threshold: 50);
        budget.Reserve(7, 600m, Now);
        budget.DequeueDomainEvents();

        budget.Spend(7, 600m, Now);

        Assert.Empty(Warnings(budget));
        Assert.True(budget.ThresholdReached);
    }

    [Fact]
    public void Revising_records_the_change()
    {
        var budget = Budget(1, amount: 10_000m);

        budget.Revise(12_000m, 80, Year, Now);
        budget.Revise(11_000m, 80, Year, Now);

        Assert.Equal(
            [(BudgetMovementKind.Revised, 2_000m, "Budget increased"), (BudgetMovementKind.Revised, -1_000m, "Budget reduced")],
            budget.Movements.Skip(1).Select(m => (m.Kind, m.Amount, m.Description)));
        Assert.Equal(11_000m, budget.Amount);
    }

    [Fact]
    public void Revising_only_the_threshold_adds_no_movement()
    {
        var budget = Budget(1);

        budget.Revise(10_000m, 60, Year, Now);

        Assert.Equal((60, 1), (budget.WarningThresholdPercent, budget.Movements.Count));
    }

    [Fact]
    public void Budget_cannot_drop_below_committed_money()
    {
        var budget = Budget(1, amount: 1_000m);
        budget.Reserve(7, 400m, Now);
        budget.Reserve(8, 250m, Now);
        budget.Spend(8, 250m, Now);

        var exception = Assert.Throws<BusinessRuleException>(() => budget.Revise(500m, 80, Year, Now));

        Assert.Equal(("budget_below_committed", "The budget cannot be set to 500.00; 650.00 is already reserved or spent."), (exception.Code, exception.Message));
        budget.Revise(650m, 80, Year, Now);
        Assert.Equal(0m, budget.Available);
    }

    [Fact]
    public void Lowering_the_threshold_below_current_use_raises_the_warning()
    {
        var budget = Budget(1, amount: 1_000m, threshold: 90);
        budget.Reserve(7, 700m, Now);

        budget.Revise(1_000m, 70, Year, Now);

        Assert.Equal(70, Assert.Single(Warnings(budget)).ThresholdPercent);
    }

    [Fact]
    public void Raising_the_amount_clears_the_warning_state()
    {
        var budget = Budget(1, amount: 1_000m, threshold: 80);
        budget.Reserve(7, 900m, Now);

        budget.Revise(2_000m, 80, Year, Now);

        Assert.False(budget.ThresholdReached);
    }

    [Fact]
    public void Budget_of_an_ended_year_cannot_be_revised()
    {
        var budget = Budget(1, year: Year - 1);

        var exception = Assert.Throws<BusinessRuleException>(() => budget.Revise(20_000m, 80, Year, Now));

        Assert.Equal(("financial_year_ended", "Financial year 2024 has ended; its budgets can no longer be changed."), (exception.Code, exception.Message));
    }

    [Fact]
    public void Next_year_budget_can_be_revised()
    {
        var budget = Budget(1, year: Year + 1);

        budget.Revise(20_000m, 75, Year, Now);

        Assert.Equal(20_000m, budget.Amount);
    }

    [Fact]
    public void Every_movement_shows_the_figures_it_left()
    {
        var budget = Budget(1, amount: 1_000m);
        budget.Reserve(7, 300m, Now);
        budget.Reserve(8, 200m, Now);
        budget.Spend(7, 300m, Now);
        budget.Release(8, 200m, "rejected", Now);

        Assert.Equal(
            [new BudgetFigures(1_000m, 0m, 0m), new(1_000m, 300m, 0m), new(1_000m, 500m, 0m), new(1_000m, 200m, 300m), new(1_000m, 0m, 300m)],
            budget.Movements.Select(m => m.FiguresAfter));
    }
}
