using BudgetGate.Application.Common;
using BudgetGate.Domain.Requisitions;

namespace BudgetGate.Application.Requisitions;

public sealed record RequisitionLineDto(
    int LineNumber,
    int CategoryId,
    string CategoryCode,
    string Description,
    decimal Quantity,
    decimal UnitPrice,
    decimal Amount);

public sealed record ReservationDto(int BudgetId, int CategoryId, string CategoryCode, decimal Amount);

public sealed record RequisitionDto(
    int Id,
    int DepartmentId,
    string DepartmentCode,
    int FinancialYear,
    string FinancialYearLabel,
    string Title,
    string? Justification,
    DateOnly? NeededBy,
    RequisitionStatus Status,
    IReadOnlyList<RequisitionStatus> AllowedTransitions,
    decimal Total,
    IReadOnlyList<RequisitionLineDto> Lines,
    IReadOnlyList<ReservationDto> Reservations,
    string RequestedBy,
    DateTimeOffset CreatedAt,
    string? SubmittedBy,
    DateTimeOffset? SubmittedAt,
    string? ApprovedBy,
    DateTimeOffset? ApprovedAt,
    string? ApprovalComment,
    string? RejectedBy,
    DateTimeOffset? RejectedAt,
    string? RejectionReason,
    string? CancelledBy,
    DateTimeOffset? CancelledAt,
    string? CancellationReason,
    string? OrderNumber,
    string? OrderedBy,
    DateTimeOffset? OrderedAt);

public sealed record RequisitionSummaryDto(
    int Id,
    int DepartmentId,
    string DepartmentCode,
    int FinancialYear,
    string Title,
    RequisitionStatus Status,
    decimal Total,
    int LineCount,
    string RequestedBy,
    DateTimeOffset CreatedAt,
    DateTimeOffset? SubmittedAt,
    string? OrderNumber);

public sealed record RequisitionLineRequest(int? CategoryId, string? Description, decimal? Quantity, decimal? UnitPrice);

public sealed record CreateRequisitionRequest(
    int? DepartmentId,
    int? FinancialYear,
    string? Title,
    string? Justification,
    DateOnly? NeededBy,
    IReadOnlyList<RequisitionLineRequest>? Lines);

public sealed record UpdateRequisitionRequest(string? Title, string? Justification, DateOnly? NeededBy);

public sealed record ApproveRequisitionRequest(string? Comment);

/// <summary>Body of a reject or cancel request.</summary>
public sealed record ReasonRequest(string? Reason);

public sealed record RequisitionQuery(
    int? DepartmentId = null,
    RequisitionStatus? Status = null,
    int? FinancialYear = null,
    string? RequestedBy = null,
    string? Search = null,
    DateOnly? CreatedFrom = null,
    DateOnly? CreatedTo = null,
    decimal? MinTotal = null,
    decimal? MaxTotal = null,
    int? Page = null,
    int? PageSize = null) : IPagedQuery;

public sealed record BudgetCheckLineDto(
    int CategoryId,
    string CategoryCode,
    string CategoryName,
    decimal Requested,
    int? BudgetId,
    decimal Available,
    decimal Shortfall,
    bool HasBudget,
    bool IsCovered);

/// <summary>How the lines of a requisition compare with the budgets they would be charged to.</summary>
public sealed record BudgetCheckDto(
    int RequisitionId,
    int FinancialYear,
    string FinancialYearLabel,
    bool Passes,
    decimal TotalRequested,
    decimal TotalShortfall,
    IReadOnlyList<BudgetCheckLineDto> Lines);

/// <summary>Thrown when a submission is refused because the budgets cannot cover it; carries the full check.</summary>
public sealed class BudgetCheckFailedException(BudgetCheckDto check, string message) : Exception(message)
{
    public const string Code = "budget_check_failed";

    public BudgetCheckDto Check { get; } = check;
}
