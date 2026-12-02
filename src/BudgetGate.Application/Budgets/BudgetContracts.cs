using BudgetGate.Application.Common;
using BudgetGate.Domain.Budgets;

namespace BudgetGate.Application.Budgets;

public sealed record BudgetFiguresDto(decimal Amount, decimal Reserved, decimal Spent, decimal Available, decimal PercentUsed)
{
    public static BudgetFiguresDto From(BudgetFigures figures) =>
        new(figures.Amount, figures.Reserved, figures.Spent, figures.Available, figures.PercentUsed);
}

public sealed record BudgetDto(
    int Id,
    int FinancialYear,
    string FinancialYearLabel,
    int DepartmentId,
    string DepartmentCode,
    string DepartmentName,
    int CategoryId,
    string CategoryCode,
    string CategoryName,
    BudgetFiguresDto Figures,
    int WarningThresholdPercent,
    bool ThresholdReached,
    DateTimeOffset CreatedAt);

public sealed record CreateBudgetRequest(int? DepartmentId, int? CategoryId, int? FinancialYear, decimal? Amount, int? WarningThresholdPercent);

public sealed record ReviseBudgetRequest(decimal? Amount, int? WarningThresholdPercent);

public sealed record BudgetQuery(
    int? FinancialYear = null,
    int? DepartmentId = null,
    int? CategoryId = null,
    bool? ThresholdReached = null,
    int? Page = null,
    int? PageSize = null) : IPagedQuery;

public sealed record BudgetMovementDto(
    int Id,
    BudgetMovementKind Kind,
    decimal Amount,
    int? RequisitionId,
    string Description,
    BudgetFiguresDto After,
    DateTimeOffset OccurredAt)
{
    public static BudgetMovementDto From(BudgetMovement movement) => new(
        movement.Id,
        movement.Kind,
        movement.Amount,
        movement.RequisitionId,
        movement.Description,
        BudgetFiguresDto.From(movement.FiguresAfter),
        movement.OccurredAt);
}

public sealed record BudgetMovementQuery(BudgetMovementKind? Kind = null, int? RequisitionId = null, int? Page = null, int? PageSize = null) : IPagedQuery;

public sealed record BudgetStatusQuery(int? FinancialYear = null, int? DepartmentId = null);

public sealed record CategoryBudgetStatusDto(
    int BudgetId,
    int CategoryId,
    string CategoryCode,
    string CategoryName,
    BudgetFiguresDto Figures,
    int WarningThresholdPercent,
    bool ThresholdReached);

public sealed record DepartmentBudgetStatusDto(
    int DepartmentId,
    string DepartmentCode,
    string DepartmentName,
    BudgetFiguresDto Totals,
    IReadOnlyList<CategoryBudgetStatusDto> Categories);

/// <summary>Budget, reserved, spent and available money for a financial year, per department and category, with totals.</summary>
public sealed record BudgetStatusDto(
    int FinancialYear,
    string Label,
    DateOnly StartDate,
    DateOnly EndDate,
    decimal YearElapsedPercent,
    BudgetFiguresDto Totals,
    IReadOnlyList<DepartmentBudgetStatusDto> Departments);
