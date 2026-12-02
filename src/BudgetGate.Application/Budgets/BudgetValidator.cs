using BudgetGate.Application.Common;
using BudgetGate.Domain.Budgets;

namespace BudgetGate.Application.Budgets;

public static class BudgetValidator
{
    public const int EarliestYear = 2000;
    public const int LatestYear = 2100;

    /// <summary>New budgets can be set for the current financial year and the next one.</summary>
    public static ValidationResult Validate(CreateBudgetRequest request, int currentYear) => new ValidationBuilder()
        .Id(request.DepartmentId, "departmentId")
        .Id(request.CategoryId, "categoryId")
        .Required(request.FinancialYear, "financialYear")
        .Range(request.FinancialYear, "financialYear", currentYear, currentYear + 1)
        .Amount(request.Amount)
        .Range(request.WarningThresholdPercent, "warningThresholdPercent", 1, 100)
        .Build();

    public static ValidationResult Validate(ReviseBudgetRequest request) => new ValidationBuilder()
        .Amount(request.Amount)
        .Range(request.WarningThresholdPercent, "warningThresholdPercent", 1, 100)
        .Build();

    public static ValidationResult Validate(BudgetQuery query) => new ValidationBuilder()
        .Range(query.FinancialYear, "financialYear", EarliestYear, LatestYear)
        .Id(query.DepartmentId, "departmentId", required: false)
        .Id(query.CategoryId, "categoryId", required: false)
        .Paging(query)
        .Build();

    public static ValidationResult Validate(BudgetMovementQuery query) => new ValidationBuilder()
        .Defined(query.Kind, "kind")
        .Id(query.RequisitionId, "requisitionId", required: false)
        .Paging(query)
        .Build();

    public static ValidationResult Validate(BudgetStatusQuery query) => new ValidationBuilder()
        .Range(query.FinancialYear, "financialYear", EarliestYear, LatestYear)
        .Id(query.DepartmentId, "departmentId", required: false)
        .Build();

    private static ValidationBuilder Amount(this ValidationBuilder builder, decimal? amount) => builder
        .Required(amount, "amount")
        .Decimal(amount, "amount", 0m, Budget.MaxAmount, 2, allowMinimum: true);
}
