using BudgetGate.Domain.Common;

namespace BudgetGate.Domain.Categories;

/// <summary>A spending category, such as equipment or travel. Budgets and requisition lines are kept per category.</summary>
public sealed class BudgetCategory : ReferenceItem
{
    private BudgetCategory()
    {
    }

    public BudgetCategory(string code, string name, DateTimeOffset now)
        : base(code, name, now)
    {
    }

    protected override string Kind => "Category";

    /// <summary>Switches the category off. Money already reserved or spent stays where it is.</summary>
    public void Deactivate() => SwitchOff();
}
