using BudgetGate.Domain.Common;

namespace BudgetGate.Domain.Departments;

/// <summary>A department that holds budgets and raises requisitions.</summary>
public sealed class Department : ReferenceItem
{
    private Department()
    {
    }

    public Department(string code, string name, DateTimeOffset now)
        : base(code, name, now)
    {
    }

    protected override string Kind => "Department";

    /// <summary>
    /// Switches the department off. Requisitions waiting for approval or an order hold reserved money and
    /// must be finished or cancelled first; drafts stay, but cannot be submitted while the department is inactive.
    /// </summary>
    public void Deactivate(int requisitionsHoldingBudget)
    {
        if (IsActive && requisitionsHoldingBudget > 0)
        {
            var noun = requisitionsHoldingBudget == 1 ? "requisition" : "requisitions";
            throw new BusinessRuleException(
                "department_has_open_requisitions",
                $"Department {Code} has {requisitionsHoldingBudget} {noun} holding budget and cannot be deactivated.");
        }

        SwitchOff();
    }
}
