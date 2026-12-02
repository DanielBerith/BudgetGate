using BudgetGate.Application.Budgets;
using BudgetGate.Application.Common;
using BudgetGate.Domain.Requisitions;

namespace BudgetGate.Application.Requisitions;

public static class RequisitionValidator
{
    public const int SearchMaxLength = 100;
    public const decimal MaxTotalFilter = 1_000_000_000_000m;

    /// <summary>Requisitions are raised for the current financial year (the default) or the next one.</summary>
    public static ValidationResult Validate(CreateRequisitionRequest request, int currentYear, DateOnly today)
    {
        var builder = new ValidationBuilder()
            .Id(request.DepartmentId, "departmentId")
            .Range(request.FinancialYear, "financialYear", currentYear, currentYear + 1)
            .Details(request.Title, request.Justification, request.NeededBy, today);
        var lines = request.Lines ?? [];
        builder.Must(lines.Count <= Requisition.MaxLines, "lines", $"Can have at most {Requisition.MaxLines} lines.");
        for (var i = 0; i < lines.Count; i++)
        {
            builder.Line(lines[i], $"lines[{i}].");
        }

        return builder.Build();
    }

    public static ValidationResult Validate(UpdateRequisitionRequest request, DateOnly today) => new ValidationBuilder()
        .Details(request.Title, request.Justification, request.NeededBy, today)
        .Build();

    public static ValidationResult Validate(RequisitionLineRequest request) => new ValidationBuilder()
        .Line(request, string.Empty)
        .Build();

    public static ValidationResult Validate(ApproveRequisitionRequest request) => new ValidationBuilder()
        .Optional(request.Comment, "comment", Requisition.ReasonMaxLength)
        .Build();

    public static ValidationResult Validate(ReasonRequest request) => new ValidationBuilder()
        .Required(request.Reason, "reason", Requisition.ReasonMaxLength)
        .Build();

    public static ValidationResult Validate(RequisitionQuery query) => new ValidationBuilder()
        .Id(query.DepartmentId, "departmentId", required: false)
        .Defined(query.Status, "status")
        .Range(query.FinancialYear, "financialYear", BudgetValidator.EarliestYear, BudgetValidator.LatestYear)
        .Optional(query.RequestedBy, "requestedBy", Requisition.ActorMaxLength)
        .Optional(query.Search, "search", SearchMaxLength)
        .Date(query.CreatedFrom, "createdFrom")
        .Date(query.CreatedTo, "createdTo")
        .DateRange(query.CreatedFrom, query.CreatedTo, "createdTo", "createdFrom")
        .Decimal(query.MinTotal, "minTotal", 0m, MaxTotalFilter, 2, allowMinimum: true)
        .Decimal(query.MaxTotal, "maxTotal", 0m, MaxTotalFilter, 2, allowMinimum: true)
        .Must(query.MinTotal is null || query.MaxTotal is null || query.MaxTotal >= query.MinTotal, "maxTotal", "Must be at least minTotal.")
        .Paging(query)
        .Build();

    private static ValidationBuilder Details(this ValidationBuilder builder, string? title, string? justification, DateOnly? neededBy, DateOnly today) => builder
        .Required(title, "title", Requisition.TitleMaxLength)
        .Optional(justification, "justification", Requisition.JustificationMaxLength)
        .Date(neededBy, "neededBy")
        .Must(neededBy is null || neededBy >= today, "neededBy", $"Must be on or after {today:yyyy-MM-dd}.");

    private static ValidationBuilder Line(this ValidationBuilder builder, RequisitionLineRequest line, string prefix) => builder
        .Id(line.CategoryId, $"{prefix}categoryId")
        .Required(line.Description, $"{prefix}description", RequisitionLine.DescriptionMaxLength)
        .Required(line.Quantity, $"{prefix}quantity")
        .Decimal(line.Quantity, $"{prefix}quantity", 0m, RequisitionLine.MaxQuantity, 2)
        .Required(line.UnitPrice, $"{prefix}unitPrice")
        .Decimal(line.UnitPrice, $"{prefix}unitPrice", 0m, RequisitionLine.MaxUnitPrice, 2);
}
