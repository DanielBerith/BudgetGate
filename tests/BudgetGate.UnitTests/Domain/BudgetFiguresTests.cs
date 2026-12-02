using BudgetGate.Domain.Budgets;

namespace BudgetGate.UnitTests.Domain;

public class BudgetFiguresTests
{
    [Fact]
    public void Available_is_the_amount_less_reserved_and_spent()
    {
        var figures = new BudgetFigures(1_000m, 300m, 200m);

        Assert.Equal((500m, 500m, 50m), (figures.Committed, figures.Available, figures.PercentUsed));
    }

    [Theory]
    [InlineData(3000, 1000, 0, 33.3)]
    [InlineData(3000, 1000, 1000, 66.7)]
    [InlineData(800, 0, 1, 0.1)]
    [InlineData(1000, 0, 1000, 100)]
    public void Percent_used_has_one_decimal(decimal amount, decimal reserved, decimal spent, decimal percent)
    {
        Assert.Equal(percent, new BudgetFigures(amount, reserved, spent).PercentUsed);
    }

    [Fact]
    public void Empty_budget_with_nothing_committed_is_unused()
    {
        Assert.Equal(0m, BudgetFigures.Zero.PercentUsed);
        Assert.Equal(100m, new BudgetFigures(0m, 0m, 5m).PercentUsed);
    }

    [Theory]
    [InlineData(1000, 800, 0, 80, true)]
    [InlineData(1000, 799.99, 0, 80, false)]
    [InlineData(1000, 400, 400, 80, true)]
    [InlineData(1000, 1000, 0, 100, true)]
    [InlineData(0, 0, 0, 1, false)]
    public void Threshold_is_reached_when_committed_money_meets_the_share(decimal amount, decimal reserved, decimal spent, int threshold, bool reached)
    {
        Assert.Equal(reached, new BudgetFigures(amount, reserved, spent).HasReached(threshold));
    }

    [Fact]
    public void Figures_add_up()
    {
        var total = BudgetFigures.Sum([new(1_000m, 100m, 50m), new(500m, 0m, 500m), BudgetFigures.Zero]);

        Assert.Equal(new BudgetFigures(1_500m, 100m, 550m), total);
        Assert.Equal(BudgetFigures.Zero, BudgetFigures.Sum([]));
    }

    [Fact]
    public void Figures_describe_themselves_with_cents()
    {
        Assert.Equal("amount 1000.00, reserved 300.50, spent 0.00", new BudgetFigures(1_000m, 300.5m, 0m).ToString());
    }
}
