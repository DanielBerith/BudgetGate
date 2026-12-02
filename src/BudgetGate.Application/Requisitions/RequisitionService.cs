using BudgetGate.Application.Abstractions;
using BudgetGate.Application.Common;
using BudgetGate.Application.Reference;
using BudgetGate.Domain.Budgets;
using BudgetGate.Domain.Categories;
using BudgetGate.Domain.Common;
using BudgetGate.Domain.Requisitions;
using Microsoft.EntityFrameworkCore;

namespace BudgetGate.Application.Requisitions;

public sealed class RequisitionService(
    IAppDbContext db,
    DepartmentService departments,
    CategoryService categories,
    ICurrentUser currentUser,
    TimeProvider timeProvider,
    FinancialYearCalendar calendar)
{
    private DateOnly Today => timeProvider.Today();

    private int CurrentYear => calendar.YearOf(Today);

    public async Task<PagedResult<RequisitionSummaryDto>> ListAsync(RequisitionQuery query, CancellationToken cancellationToken)
    {
        RequisitionValidator.Validate(query).ThrowIfInvalid();

        var requisitions = db.Requisitions.AsNoTracking();
        if (query.DepartmentId is { } departmentId)
        {
            requisitions = requisitions.Where(r => r.DepartmentId == departmentId);
        }

        if (query.Status is { } status)
        {
            requisitions = requisitions.Where(r => r.Status == status);
        }

        if (query.FinancialYear is { } year)
        {
            requisitions = requisitions.Where(r => r.FinancialYear == year);
        }

        if (!string.IsNullOrWhiteSpace(query.RequestedBy))
        {
            var requestedBy = query.RequestedBy.Trim();
            requisitions = requisitions.Where(r => r.RequestedBy == requestedBy);
        }

        if (!string.IsNullOrWhiteSpace(query.Search))
        {
            var pattern = SearchPattern.Contains(query.Search);
            requisitions = requisitions.Where(r => EF.Functions.Like(r.Title, pattern, SearchPattern.EscapeCharacter));
        }

        if (query.CreatedFrom is { } from)
        {
            var start = from.StartOfDayUtc();
            requisitions = requisitions.Where(r => r.CreatedAt >= start);
        }

        if (query.CreatedTo is { } to)
        {
            var end = to.AddDays(1).StartOfDayUtc();
            requisitions = requisitions.Where(r => r.CreatedAt < end);
        }

        if (query.MinTotal is { } minTotal)
        {
            requisitions = requisitions.Where(r => r.Total >= minTotal);
        }

        if (query.MaxTotal is { } maxTotal)
        {
            requisitions = requisitions.Where(r => r.Total <= maxTotal);
        }

        var rows =
            from requisition in requisitions
            join department in db.Departments on requisition.DepartmentId equals department.Id
            orderby requisition.Id descending
            select new RequisitionSummaryDto(
                requisition.Id,
                requisition.DepartmentId,
                department.Code,
                requisition.FinancialYear,
                requisition.Title,
                requisition.Status,
                requisition.Total,
                requisition.Lines.Count,
                requisition.RequestedBy,
                requisition.CreatedAt,
                requisition.SubmittedAt,
                requisition.OrderNumber);
        return await rows.ToPagedResultAsync(query, cancellationToken);
    }

    public async Task<RequisitionDto> GetAsync(int id, CancellationToken cancellationToken) =>
        await ToDtoAsync(await LoadAsync(id, tracking: false, cancellationToken), cancellationToken);

    public async Task<RequisitionDto> CreateAsync(CreateRequisitionRequest request, CancellationToken cancellationToken)
    {
        RequisitionValidator.Validate(request, CurrentYear, Today).ThrowIfInvalid();

        var department = await departments.RequireActiveAsync(request.DepartmentId!.Value, cancellationToken);
        var requisition = new Requisition(
            department.Id,
            request.FinancialYear ?? CurrentYear,
            request.Title!,
            request.Justification,
            request.NeededBy,
            currentUser.Name,
            timeProvider.GetUtcNow());
        foreach (var line in request.Lines ?? [])
        {
            requisition.AddLine(await LineDetailsAsync(line, cancellationToken));
        }

        db.Requisitions.Add(requisition);
        await db.SaveChangesAsync(cancellationToken);
        return await ToDtoAsync(requisition, cancellationToken);
    }

    public async Task<RequisitionDto> UpdateAsync(int id, UpdateRequisitionRequest request, CancellationToken cancellationToken)
    {
        RequisitionValidator.Validate(request, Today).ThrowIfInvalid();

        var requisition = await LoadAsync(id, tracking: true, cancellationToken);
        requisition.UpdateDetails(request.Title!, request.Justification, request.NeededBy);
        await db.SaveChangesAsync(cancellationToken);
        return await ToDtoAsync(requisition, cancellationToken);
    }

    public async Task<RequisitionDto> AddLineAsync(int id, RequisitionLineRequest request, CancellationToken cancellationToken)
    {
        RequisitionValidator.Validate(request).ThrowIfInvalid();

        var requisition = await LoadAsync(id, tracking: true, cancellationToken);
        requisition.AddLine(await LineDetailsAsync(request, cancellationToken));
        await db.SaveChangesAsync(cancellationToken);
        return await ToDtoAsync(requisition, cancellationToken);
    }

    public async Task<RequisitionDto> UpdateLineAsync(int id, int lineNumber, RequisitionLineRequest request, CancellationToken cancellationToken)
    {
        RequisitionValidator.Validate(request).ThrowIfInvalid();

        var requisition = await LoadAsync(id, tracking: true, cancellationToken);
        requisition.UpdateLine(lineNumber, await LineDetailsAsync(request, cancellationToken));
        await db.SaveChangesAsync(cancellationToken);
        return await ToDtoAsync(requisition, cancellationToken);
    }

    public async Task<RequisitionDto> RemoveLineAsync(int id, int lineNumber, CancellationToken cancellationToken)
    {
        var requisition = await LoadAsync(id, tracking: true, cancellationToken);
        requisition.RemoveLine(lineNumber);
        await db.SaveChangesAsync(cancellationToken);
        return await ToDtoAsync(requisition, cancellationToken);
    }

    /// <summary>Compares the lines with the budgets they would be charged to, without reserving anything.</summary>
    public async Task<BudgetCheckDto> CheckBudgetAsync(int id, CancellationToken cancellationToken)
    {
        var requisition = await LoadAsync(id, tracking: false, cancellationToken);
        var budgets = await BudgetsForCategoriesAsync(requisition, tracking: false, cancellationToken);
        return await ToDtoAsync(requisition, requisition.CheckBudget(budgets), cancellationToken);
    }

    /// <summary>
    /// Submits a draft and reserves its money. If another request changes one of the budgets first, the
    /// submission starts again from the new figures, so two requests can never reserve the same money.
    /// </summary>
    public Task<RequisitionDto> SubmitAsync(int id, CancellationToken cancellationToken) =>
        ConcurrencyRetry.RunAsync(db, async () =>
        {
            var requisition = await LoadAsync(id, tracking: true, cancellationToken);
            Requisition.Transitions.EnsureCanTransition(requisition.Status, RequisitionStatus.Submitted);
            await departments.RequireActiveAsync(requisition.DepartmentId, cancellationToken);
            foreach (var categoryId in requisition.CategoryIds)
            {
                await categories.RequireActiveAsync(categoryId, cancellationToken);
            }

            var budgets = await BudgetsForCategoriesAsync(requisition, tracking: true, cancellationToken);
            var check = requisition.CheckBudget(budgets);
            if (requisition.Lines.Count > 0 && requisition.FinancialYear >= CurrentYear && !check.Passes)
            {
                var dto = await ToDtoAsync(requisition, check, cancellationToken);
                throw new BudgetCheckFailedException(dto, DescribeFailure(dto));
            }

            requisition.Submit(budgets, CurrentYear, currentUser.Name, timeProvider.GetUtcNow());
            await db.SaveChangesAsync(cancellationToken);
            return await ToDtoAsync(requisition, cancellationToken);
        });

    public async Task<RequisitionDto> ApproveAsync(int id, ApproveRequisitionRequest request, CancellationToken cancellationToken)
    {
        RequisitionValidator.Validate(request).ThrowIfInvalid();

        var requisition = await LoadAsync(id, tracking: true, cancellationToken);
        requisition.Approve(currentUser.Name, request.Comment, timeProvider.GetUtcNow());
        await db.SaveChangesAsync(cancellationToken);
        return await ToDtoAsync(requisition, cancellationToken);
    }

    public Task<RequisitionDto> RejectAsync(int id, ReasonRequest request, CancellationToken cancellationToken)
    {
        RequisitionValidator.Validate(request).ThrowIfInvalid();

        return ChangeBudgetsAsync(id, (requisition, budgets) =>
            requisition.Reject(currentUser.Name, request.Reason!, budgets, timeProvider.GetUtcNow()), cancellationToken);
    }

    public Task<RequisitionDto> CancelAsync(int id, ReasonRequest request, CancellationToken cancellationToken)
    {
        RequisitionValidator.Validate(request).ThrowIfInvalid();

        return ChangeBudgetsAsync(id, (requisition, budgets) =>
            requisition.Cancel(currentUser.Name, request.Reason!, budgets, timeProvider.GetUtcNow()), cancellationToken);
    }

    public Task<RequisitionDto> ConvertToOrderAsync(int id, CancellationToken cancellationToken) =>
        ChangeBudgetsAsync(id, (requisition, budgets) =>
            requisition.ConvertToOrder(currentUser.Name, budgets, timeProvider.GetUtcNow()), cancellationToken);

    private Task<RequisitionDto> ChangeBudgetsAsync(int id, Action<Requisition, IReadOnlyList<Budget>> change, CancellationToken cancellationToken) =>
        ConcurrencyRetry.RunAsync(db, async () =>
        {
            var requisition = await LoadAsync(id, tracking: true, cancellationToken);
            var budgetIds = requisition.Reservations.Select(r => r.BudgetId).ToList();
            var budgets = await db.Budgets.Where(b => budgetIds.Contains(b.Id)).ToListAsync(cancellationToken);
            change(requisition, budgets);
            await db.SaveChangesAsync(cancellationToken);
            return await ToDtoAsync(requisition, cancellationToken);
        });

    private async Task<Requisition> LoadAsync(int id, bool tracking, CancellationToken cancellationToken)
    {
        var requisitions = db.Requisitions.Include(r => r.Lines);
        return await (tracking ? requisitions : requisitions.AsNoTracking())
            .FindRequiredAsync(id, Requisition.EntityName, cancellationToken);
    }

    private async Task<List<Budget>> BudgetsForCategoriesAsync(Requisition requisition, bool tracking, CancellationToken cancellationToken)
    {
        var categoryIds = requisition.CategoryIds;
        var budgets = db.Budgets.Where(b =>
            b.DepartmentId == requisition.DepartmentId
            && b.FinancialYear == requisition.FinancialYear
            && categoryIds.Contains(b.CategoryId));
        return await (tracking ? budgets : budgets.AsNoTracking()).ToListAsync(cancellationToken);
    }

    private async Task<RequisitionLineDetails> LineDetailsAsync(RequisitionLineRequest line, CancellationToken cancellationToken)
    {
        var category = await categories.RequireActiveAsync(line.CategoryId!.Value, cancellationToken);
        return new RequisitionLineDetails(category.Id, line.Description!, line.Quantity!.Value, line.UnitPrice!.Value);
    }

    private async Task<Dictionary<int, BudgetCategory>> CategoriesAsync(IEnumerable<int> ids, CancellationToken cancellationToken)
    {
        var wanted = ids.Distinct().ToList();
        return await db.Categories.AsNoTracking().Where(c => wanted.Contains(c.Id)).ToDictionaryAsync(c => c.Id, cancellationToken);
    }

    private async Task<RequisitionDto> ToDtoAsync(Requisition requisition, CancellationToken cancellationToken)
    {
        var department = await db.Departments.AsNoTracking().SingleAsync(d => d.Id == requisition.DepartmentId, cancellationToken);
        var lookup = await CategoriesAsync(
            requisition.Lines.Select(l => l.CategoryId).Concat(requisition.Reservations.Select(r => r.CategoryId)),
            cancellationToken);
        return new RequisitionDto(
            requisition.Id,
            requisition.DepartmentId,
            department.Code,
            requisition.FinancialYear,
            calendar.Label(requisition.FinancialYear),
            requisition.Title,
            requisition.Justification,
            requisition.NeededBy,
            requisition.Status,
            requisition.AllowedTransitions,
            requisition.Total,
            requisition.Lines
                .OrderBy(l => l.LineNumber)
                .Select(l => new RequisitionLineDto(l.LineNumber, l.CategoryId, lookup[l.CategoryId].Code, l.Description, l.Quantity, l.UnitPrice, l.Amount))
                .ToList(),
            requisition.Reservations
                .Select(r => new ReservationDto(r.BudgetId, r.CategoryId, lookup[r.CategoryId].Code, r.Amount))
                .ToList(),
            requisition.RequestedBy,
            requisition.CreatedAt,
            requisition.SubmittedBy,
            requisition.SubmittedAt,
            requisition.ApprovedBy,
            requisition.ApprovedAt,
            requisition.ApprovalComment,
            requisition.RejectedBy,
            requisition.RejectedAt,
            requisition.RejectionReason,
            requisition.CancelledBy,
            requisition.CancelledAt,
            requisition.CancellationReason,
            requisition.OrderNumber,
            requisition.OrderedBy,
            requisition.OrderedAt);
    }

    private async Task<BudgetCheckDto> ToDtoAsync(Requisition requisition, BudgetCheckResult check, CancellationToken cancellationToken)
    {
        var lookup = await CategoriesAsync(check.Lines.Select(l => l.CategoryId), cancellationToken);
        return new BudgetCheckDto(
            requisition.Id,
            requisition.FinancialYear,
            calendar.Label(requisition.FinancialYear),
            check.Passes,
            check.TotalRequested,
            check.TotalShortfall,
            check.Lines
                .Select(l => new BudgetCheckLineDto(
                    l.CategoryId,
                    lookup[l.CategoryId].Code,
                    lookup[l.CategoryId].Name,
                    l.Requested,
                    l.BudgetId,
                    l.Available,
                    l.Shortfall,
                    l.HasBudget,
                    l.IsCovered))
                .ToList());
    }

    private static string DescribeFailure(BudgetCheckDto check)
    {
        var problems = check.Lines
            .Where(l => !l.IsCovered)
            .Select(l => l.HasBudget
                ? $"{l.CategoryCode} needs {Money.Format(l.Requested)} but only {Money.Format(l.Available)} is available"
                : $"{l.CategoryCode} has no budget for {check.FinancialYearLabel}");
        return $"The budget check failed: {string.Join("; ", problems)}.";
    }
}
