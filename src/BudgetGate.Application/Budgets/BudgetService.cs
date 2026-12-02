using BudgetGate.Application.Abstractions;
using BudgetGate.Application.Common;
using BudgetGate.Application.Reference;
using BudgetGate.Domain.Budgets;
using BudgetGate.Domain.Categories;
using BudgetGate.Domain.Departments;
using Microsoft.EntityFrameworkCore;

namespace BudgetGate.Application.Budgets;

public sealed class BudgetService(
    IAppDbContext db,
    DepartmentService departments,
    CategoryService categories,
    TimeProvider timeProvider,
    FinancialYearCalendar calendar)
{
    private int CurrentYear => calendar.YearOf(timeProvider.Today());

    public async Task<PagedResult<BudgetDto>> ListAsync(BudgetQuery query, CancellationToken cancellationToken)
    {
        BudgetValidator.Validate(query).ThrowIfInvalid();

        var budgets = db.Budgets.AsNoTracking();
        if (query.FinancialYear is { } year)
        {
            budgets = budgets.Where(b => b.FinancialYear == year);
        }

        if (query.DepartmentId is { } departmentId)
        {
            budgets = budgets.Where(b => b.DepartmentId == departmentId);
        }

        if (query.CategoryId is { } categoryId)
        {
            budgets = budgets.Where(b => b.CategoryId == categoryId);
        }

        if (query.ThresholdReached is { } reached)
        {
            budgets = budgets.Where(b => b.ThresholdReached == reached);
        }

        var rows =
            from budget in budgets
            join department in db.Departments on budget.DepartmentId equals department.Id
            join category in db.Categories on budget.CategoryId equals category.Id
            orderby budget.FinancialYear descending, department.Code, category.Code
            select new BudgetRow(budget, department, category);
        return await rows.ToPagedResultAsync(query, ToDto, cancellationToken);
    }

    public async Task<BudgetDto> GetAsync(int id, CancellationToken cancellationToken)
    {
        var budget = await db.Budgets.AsNoTracking().FindRequiredAsync(id, Budget.EntityName, cancellationToken);
        return await ToDtoAsync(budget, cancellationToken);
    }

    public async Task<BudgetDto> CreateAsync(CreateBudgetRequest request, CancellationToken cancellationToken)
    {
        BudgetValidator.Validate(request, CurrentYear).ThrowIfInvalid();

        var department = await departments.RequireActiveAsync(request.DepartmentId!.Value, cancellationToken);
        var category = await categories.RequireActiveAsync(request.CategoryId!.Value, cancellationToken);
        var year = request.FinancialYear!.Value;
        var exists = await db.Budgets.AnyAsync(
            b => b.DepartmentId == department.Id && b.CategoryId == category.Id && b.FinancialYear == year,
            cancellationToken);
        if (exists)
        {
            throw new ConflictException($"A budget for {department.Code} / {category.Code} in {calendar.Label(year)} already exists.");
        }

        var budget = new Budget(
            department.Id,
            category.Id,
            year,
            request.Amount!.Value,
            request.WarningThresholdPercent ?? Budget.DefaultWarningThresholdPercent,
            timeProvider.GetUtcNow());
        db.Budgets.Add(budget);
        await db.SaveChangesAsync(cancellationToken);
        return ToDto(new BudgetRow(budget, department, category));
    }

    /// <summary>Changes the amount or threshold; retried if a requisition reserves money from the budget at the same time.</summary>
    public Task<BudgetDto> ReviseAsync(int id, ReviseBudgetRequest request, CancellationToken cancellationToken)
    {
        BudgetValidator.Validate(request).ThrowIfInvalid();

        return ConcurrencyRetry.RunAsync(db, async () =>
        {
            var budget = await db.Budgets.FindRequiredAsync(id, Budget.EntityName, cancellationToken);
            budget.Revise(
                request.Amount!.Value,
                request.WarningThresholdPercent ?? budget.WarningThresholdPercent,
                CurrentYear,
                timeProvider.GetUtcNow());
            await db.SaveChangesAsync(cancellationToken);
            return await ToDtoAsync(budget, cancellationToken);
        });
    }

    public async Task<PagedResult<BudgetMovementDto>> MovementsAsync(int id, BudgetMovementQuery query, CancellationToken cancellationToken)
    {
        BudgetValidator.Validate(query).ThrowIfInvalid();
        await db.Budgets.AsNoTracking().FindRequiredAsync(id, Budget.EntityName, cancellationToken);

        var movements = db.BudgetMovements.AsNoTracking().Where(m => m.BudgetId == id);
        if (query.Kind is { } kind)
        {
            movements = movements.Where(m => m.Kind == kind);
        }

        if (query.RequisitionId is { } requisitionId)
        {
            movements = movements.Where(m => m.RequisitionId == requisitionId);
        }

        return await movements.OrderBy(m => m.Id).ToPagedResultAsync(query, BudgetMovementDto.From, cancellationToken);
    }

    /// <summary>Budget, reserved, spent and available money for one financial year, by department and category.</summary>
    public async Task<BudgetStatusDto> StatusAsync(BudgetStatusQuery query, CancellationToken cancellationToken)
    {
        BudgetValidator.Validate(query).ThrowIfInvalid();

        var today = timeProvider.Today();
        var year = query.FinancialYear ?? calendar.YearOf(today);
        var budgets = db.Budgets.AsNoTracking().Where(b => b.FinancialYear == year);
        if (query.DepartmentId is { } departmentId)
        {
            budgets = budgets.Where(b => b.DepartmentId == departmentId);
        }

        var rows = await (
            from budget in budgets
            join department in db.Departments on budget.DepartmentId equals department.Id
            join category in db.Categories on budget.CategoryId equals category.Id
            select new BudgetRow(budget, department, category)).ToListAsync(cancellationToken);

        var byDepartment = rows
            .GroupBy(r => r.Department.Id)
            .Select(g =>
            {
                var department = g.First().Department;
                var lines = g
                    .OrderBy(r => r.Category.Code, StringComparer.Ordinal)
                    .Select(r => new CategoryBudgetStatusDto(
                        r.Budget.Id,
                        r.Category.Id,
                        r.Category.Code,
                        r.Category.Name,
                        BudgetFiguresDto.From(r.Budget.Figures),
                        r.Budget.WarningThresholdPercent,
                        r.Budget.ThresholdReached))
                    .ToList();
                var totals = BudgetFigures.Sum(g.Select(r => r.Budget.Figures));
                return new DepartmentBudgetStatusDto(department.Id, department.Code, department.Name, BudgetFiguresDto.From(totals), lines);
            })
            .OrderBy(d => d.DepartmentCode, StringComparer.Ordinal)
            .ToList();

        var period = calendar.Period(year);
        return new BudgetStatusDto(
            year,
            period.Label,
            period.Start,
            period.End,
            calendar.ElapsedPercent(year, today),
            BudgetFiguresDto.From(BudgetFigures.Sum(rows.Select(r => r.Budget.Figures))),
            byDepartment);
    }

    private async Task<BudgetDto> ToDtoAsync(Budget budget, CancellationToken cancellationToken)
    {
        var department = await db.Departments.AsNoTracking().SingleAsync(d => d.Id == budget.DepartmentId, cancellationToken);
        var category = await db.Categories.AsNoTracking().SingleAsync(c => c.Id == budget.CategoryId, cancellationToken);
        return ToDto(new BudgetRow(budget, department, category));
    }

    private BudgetDto ToDto(BudgetRow row) => new(
        row.Budget.Id,
        row.Budget.FinancialYear,
        calendar.Label(row.Budget.FinancialYear),
        row.Department.Id,
        row.Department.Code,
        row.Department.Name,
        row.Category.Id,
        row.Category.Code,
        row.Category.Name,
        BudgetFiguresDto.From(row.Budget.Figures),
        row.Budget.WarningThresholdPercent,
        row.Budget.ThresholdReached,
        row.Budget.CreatedAt);

    private sealed record BudgetRow(Budget Budget, Department Department, BudgetCategory Category);
}
