using BudgetGate.Domain.Common;

namespace BudgetGate.Domain.Requisitions;

public sealed record RequisitionApproved(
    int RequisitionId,
    int DepartmentId,
    int FinancialYear,
    decimal Total,
    string SubmittedBy,
    string ApprovedBy,
    DateTimeOffset OccurredAt) : IDomainEvent;
