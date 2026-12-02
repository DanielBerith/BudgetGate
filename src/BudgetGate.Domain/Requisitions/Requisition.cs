using System.Globalization;
using BudgetGate.Domain.Budgets;
using BudgetGate.Domain.Common;

namespace BudgetGate.Domain.Requisitions;

public enum RequisitionStatus
{
    Draft,
    Submitted,
    Approved,
    Ordered,
    Rejected,
    Cancelled,
}

/// <summary>
/// A request to buy something, charged to the budgets of its department for one financial year. Submitting
/// reserves the money in every budget the lines touch, or in none of them; rejecting or cancelling releases
/// it; converting to an order turns it into spend.
/// </summary>
public sealed class Requisition : AggregateRoot
{
    public const string EntityName = "Requisition";
    public const int TitleMaxLength = 200;
    public const int JustificationMaxLength = 1000;
    public const int ActorMaxLength = 100;
    public const int ReasonMaxLength = 500;
    public const int MaxLines = 100;

    public static readonly StatusTransitions<RequisitionStatus> Transitions = new StatusTransitions<RequisitionStatus>(EntityName)
        .Allow(RequisitionStatus.Draft, RequisitionStatus.Submitted, RequisitionStatus.Cancelled)
        .Allow(RequisitionStatus.Submitted, RequisitionStatus.Approved, RequisitionStatus.Rejected, RequisitionStatus.Cancelled)
        .Allow(RequisitionStatus.Approved, RequisitionStatus.Ordered, RequisitionStatus.Cancelled);

    private readonly List<RequisitionLine> _lines = [];
    private readonly List<BudgetReservation> _reservations = [];

    private Requisition()
    {
    }

    public Requisition(int departmentId, int financialYear, string title, string? justification, DateOnly? neededBy, string requestedBy, DateTimeOffset now)
    {
        DepartmentId = departmentId;
        FinancialYear = financialYear;
        SetDetails(title, justification, neededBy);
        RequestedBy = Guard.Text(requestedBy, "Requested by", ActorMaxLength);
        CreatedAt = now;
    }

    public int DepartmentId { get; private set; }

    public int FinancialYear { get; private set; }

    public string Title { get; private set; } = string.Empty;

    public string? Justification { get; private set; }

    public DateOnly? NeededBy { get; private set; }

    public RequisitionStatus Status { get; private set; } = RequisitionStatus.Draft;

    public decimal Total { get; private set; }

    public string RequestedBy { get; private set; } = string.Empty;

    public DateTimeOffset CreatedAt { get; private set; }

    public string? SubmittedBy { get; private set; }

    public DateTimeOffset? SubmittedAt { get; private set; }

    public string? ApprovedBy { get; private set; }

    public DateTimeOffset? ApprovedAt { get; private set; }

    public string? ApprovalComment { get; private set; }

    public string? RejectedBy { get; private set; }

    public DateTimeOffset? RejectedAt { get; private set; }

    public string? RejectionReason { get; private set; }

    public string? CancelledBy { get; private set; }

    public DateTimeOffset? CancelledAt { get; private set; }

    public string? CancellationReason { get; private set; }

    public string? OrderNumber { get; private set; }

    public string? OrderedBy { get; private set; }

    public DateTimeOffset? OrderedAt { get; private set; }

    public IReadOnlyList<RequisitionLine> Lines => _lines;

    public IReadOnlyList<BudgetReservation> Reservations => _reservations;

    public IReadOnlyList<RequisitionStatus> AllowedTransitions => Transitions.AllowedFrom(Status);

    /// <summary>The money asked for per category, which is what the budget check and the reservation use.</summary>
    public IReadOnlyList<BudgetDemand> Demands => _lines
        .GroupBy(l => l.CategoryId)
        .OrderBy(g => g.Key)
        .Select(g => new BudgetDemand(g.Key, g.Sum(l => l.Amount)))
        .ToList();

    public IReadOnlyList<int> CategoryIds => _lines.Select(l => l.CategoryId).Distinct().Order().ToList();

    public static string OrderNumberFor(int financialYear, int requisitionId) =>
        string.Create(CultureInfo.InvariantCulture, $"PO-{financialYear}-{requisitionId:00000}");

    public void UpdateDetails(string title, string? justification, DateOnly? neededBy)
    {
        EnsureDraft();
        SetDetails(title, justification, neededBy);
    }

    public RequisitionLine AddLine(RequisitionLineDetails details)
    {
        EnsureDraft();
        if (_lines.Count >= MaxLines)
        {
            throw new BusinessRuleException("too_many_lines", $"A requisition can have at most {MaxLines} lines.");
        }

        var line = new RequisitionLine(_lines.Count == 0 ? 1 : _lines.Max(l => l.LineNumber) + 1, details);
        _lines.Add(line);
        RecalculateTotal();
        return line;
    }

    public RequisitionLine UpdateLine(int lineNumber, RequisitionLineDetails details)
    {
        EnsureDraft();
        var line = FindLine(lineNumber);
        line.Change(details);
        RecalculateTotal();
        return line;
    }

    public void RemoveLine(int lineNumber)
    {
        EnsureDraft();
        _lines.Remove(FindLine(lineNumber));
        RecalculateTotal();
    }

    /// <summary>Checks the lines against the budgets of the department and year without changing anything.</summary>
    public BudgetCheckResult CheckBudget(IEnumerable<Budget> budgets) =>
        BudgetChecker.Check(Demands, MatchingBudgets(budgets).Select(BudgetSnapshot.Of));

    /// <summary>
    /// Submits the requisition and reserves the money for each category in the matching budget. Nothing is
    /// reserved unless every category is covered.
    /// </summary>
    public void Submit(IReadOnlyList<Budget> budgets, int currentFinancialYear, string by, DateTimeOffset now)
    {
        Transitions.EnsureCanTransition(Status, RequisitionStatus.Submitted);
        if (_lines.Count == 0)
        {
            throw new BusinessRuleException("empty_requisition", $"Requisition {Id} has no lines.");
        }

        if (FinancialYear < currentFinancialYear)
        {
            throw new BusinessRuleException(
                "financial_year_ended",
                $"Financial year {FinancialYear} has ended; requisitions can no longer be submitted against it.");
        }

        var check = CheckBudget(budgets);
        if (!check.Passes)
        {
            throw new BusinessRuleException("budget_check_failed", DescribeFailure(check));
        }

        var matching = MatchingBudgets(budgets).ToDictionary(b => b.CategoryId);
        foreach (var line in check.Lines)
        {
            var budget = matching[line.CategoryId];
            budget.Reserve(Id, line.Requested, now);
            _reservations.Add(new BudgetReservation(budget.Id, line.CategoryId, line.Requested));
        }

        Status = RequisitionStatus.Submitted;
        SubmittedBy = Guard.Text(by, "Submitted by", ActorMaxLength);
        SubmittedAt = now;
    }

    /// <summary>Approves a submitted requisition. The person who submitted it cannot approve it.</summary>
    public void Approve(string by, string? comment, DateTimeOffset now)
    {
        Transitions.EnsureCanTransition(Status, RequisitionStatus.Approved);
        var approver = Guard.Text(by, "Approved by", ActorMaxLength);
        if (string.Equals(approver, SubmittedBy, StringComparison.OrdinalIgnoreCase))
        {
            throw new BusinessRuleException(
                "self_approval",
                $"Requisition {Id} was submitted by {SubmittedBy} and must be approved by someone else.");
        }

        Status = RequisitionStatus.Approved;
        ApprovedBy = approver;
        ApprovedAt = now;
        ApprovalComment = Guard.OptionalText(comment, "Comment", ReasonMaxLength);
        var (departmentId, year, total, submittedBy) = (DepartmentId, FinancialYear, Total, SubmittedBy!);
        Raise(() => new RequisitionApproved(Id, departmentId, year, total, submittedBy, approver, now));
    }

    public void Reject(string by, string reason, IReadOnlyList<Budget> budgets, DateTimeOffset now)
    {
        Transitions.EnsureCanTransition(Status, RequisitionStatus.Rejected);
        var rejectionReason = Guard.Text(reason, "Reason", ReasonMaxLength);
        ReleaseReservations(budgets, "rejected", now);
        Status = RequisitionStatus.Rejected;
        RejectedBy = Guard.Text(by, "Rejected by", ActorMaxLength);
        RejectedAt = now;
        RejectionReason = rejectionReason;
    }

    /// <summary>Cancels a draft, submitted or approved requisition and releases any money it holds.</summary>
    public void Cancel(string by, string reason, IReadOnlyList<Budget> budgets, DateTimeOffset now)
    {
        Transitions.EnsureCanTransition(Status, RequisitionStatus.Cancelled);
        var cancellationReason = Guard.Text(reason, "Reason", ReasonMaxLength);
        ReleaseReservations(budgets, "cancelled", now);
        Status = RequisitionStatus.Cancelled;
        CancelledBy = Guard.Text(by, "Cancelled by", ActorMaxLength);
        CancelledAt = now;
        CancellationReason = cancellationReason;
    }

    /// <summary>Turns an approved requisition into an order: the reserved money becomes spend.</summary>
    public void ConvertToOrder(string by, IReadOnlyList<Budget> budgets, DateTimeOffset now)
    {
        Transitions.EnsureCanTransition(Status, RequisitionStatus.Ordered);
        foreach (var reservation in _reservations)
        {
            BudgetFor(reservation, budgets).Spend(Id, reservation.Amount, now);
        }

        Status = RequisitionStatus.Ordered;
        OrderNumber = OrderNumberFor(FinancialYear, Id);
        OrderedBy = Guard.Text(by, "Ordered by", ActorMaxLength);
        OrderedAt = now;
    }

    internal static string DescribeFailure(BudgetCheckResult check)
    {
        var parts = new List<string>();
        foreach (var line in check.Lines.Where(l => !l.IsCovered))
        {
            parts.Add(line.HasBudget
                ? $"category {line.CategoryId} needs {Money.Format(line.Requested)} but only {Money.Format(line.Available)} is available"
                : $"category {line.CategoryId} has no budget");
        }

        return $"The budget check failed: {string.Join("; ", parts)}.";
    }

    private IEnumerable<Budget> MatchingBudgets(IEnumerable<Budget> budgets) =>
        budgets.Where(b => b.DepartmentId == DepartmentId && b.FinancialYear == FinancialYear);

    private void ReleaseReservations(IReadOnlyList<Budget> budgets, string reason, DateTimeOffset now)
    {
        foreach (var reservation in _reservations)
        {
            BudgetFor(reservation, budgets).Release(Id, reservation.Amount, reason, now);
        }
    }

    private static Budget BudgetFor(BudgetReservation reservation, IReadOnlyList<Budget> budgets) =>
        budgets.FirstOrDefault(b => b.Id == reservation.BudgetId)
            ?? throw new InvalidOperationException($"Budget {reservation.BudgetId} holding the reservation was not supplied.");

    private RequisitionLine FindLine(int lineNumber) =>
        _lines.FirstOrDefault(l => l.LineNumber == lineNumber)
            ?? throw new NotFoundException("Requisition line", lineNumber);

    private void EnsureDraft()
    {
        if (Status != RequisitionStatus.Draft)
        {
            throw new BusinessRuleException("requisition_not_draft", $"Requisition {Id} is {Status}; only drafts can be changed.");
        }
    }

    private void SetDetails(string title, string? justification, DateOnly? neededBy)
    {
        Title = Guard.Text(title, "Title", TitleMaxLength);
        Justification = Guard.OptionalText(justification, "Justification", JustificationMaxLength);
        NeededBy = neededBy;
    }

    private void RecalculateTotal() => Total = _lines.Sum(l => l.Amount);
}
