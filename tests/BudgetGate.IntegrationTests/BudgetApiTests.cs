using System.Net;
using BudgetGate.Application.Budgets;
using BudgetGate.Application.Common;
using BudgetGate.Domain.Budgets;
using BudgetGate.IntegrationTests.Infrastructure;

namespace BudgetGate.IntegrationTests;

public class BudgetApiTests(ApiFactory factory) : IClassFixture<ApiFactory>
{
    private readonly TestApi _api = factory.Api();

    [Fact]
    public async Task New_budget_has_everything_available()
    {
        var department = await _api.CreateDepartmentAsync();
        var category = await _api.CreateCategoryAsync();

        var response = await _api.PostBudgetAsync(department.Id, category.Id, 25_000m);

        var budget = await response.ReadAsync<BudgetDto>(HttpStatusCode.Created);
        Assert.Equal($"/api/budgets/{budget.Id}", response.Headers.Location?.OriginalString);
        Assert.Equal((2025, "2025/26", department.Code, category.Code, 80, false), (budget.FinancialYear, budget.FinancialYearLabel, budget.DepartmentCode, budget.CategoryCode, budget.WarningThresholdPercent, budget.ThresholdReached));
        Assert.Equal(new BudgetFiguresDto(25_000m, 0m, 0m, 25_000m, 0m), budget.Figures);
        Assert.Equal(budget, await _api.GetBudgetAsync(budget.Id));
    }

    [Fact]
    public async Task Budget_can_be_set_for_next_year_but_not_for_past_years()
    {
        var department = await _api.CreateDepartmentAsync();
        var category = await _api.CreateCategoryAsync();

        var next = await _api.CreateBudgetAsync(department.Id, category.Id, 1_000m, year: 2026);
        var past = await (await _api.PostBudgetAsync(department.Id, category.Id, 1_000m, year: 2024)).ProblemAsync(HttpStatusCode.BadRequest);

        Assert.Equal("2026/27", next.FinancialYearLabel);
        Assert.Equal(["Must be between 2025 and 2026."], past.FieldErrors("financialYear"));
    }

    [Fact]
    public async Task One_budget_per_department_category_and_year()
    {
        var budget = await _api.NewBudgetAsync();

        var problem = await (await _api.PostBudgetAsync(budget.DepartmentId, budget.CategoryId, 5m)).ProblemAsync(HttpStatusCode.Conflict);

        Assert.Equal($"A budget for {budget.DepartmentCode} / {budget.CategoryCode} in 2025/26 already exists.", problem.GetProperty("detail").GetString());
    }

    [Fact]
    public async Task Budget_needs_an_active_department_and_category()
    {
        var department = await _api.CreateDepartmentAsync();
        var category = await _api.CreateCategoryAsync();
        await _api.Client.PostAsync($"/api/categories/{category.Id}/deactivate", null);

        var inactive = await (await _api.PostBudgetAsync(department.Id, category.Id, 100m)).ProblemAsync(HttpStatusCode.UnprocessableEntity);
        var unknown = await (await _api.PostBudgetAsync(999999, category.Id, 100m)).ProblemAsync(HttpStatusCode.NotFound);

        Assert.Equal("category_inactive", inactive.Code());
        Assert.Equal("Department 999999 was not found.", unknown.GetProperty("detail").GetString());
    }

    [Fact]
    public async Task Revising_changes_the_amount_and_threshold()
    {
        var budget = await _api.NewBudgetAsync(1_000m);

        var revised = await (await _api.Client.PutJsonAsync($"/api/budgets/{budget.Id}", new ReviseBudgetRequest(1_500m, 60))).ReadAsync<BudgetDto>();
        var keepsThreshold = await (await _api.Client.PutJsonAsync($"/api/budgets/{budget.Id}", new ReviseBudgetRequest(1_400m, null))).ReadAsync<BudgetDto>();

        Assert.Equal((1_500m, 60), (revised.Figures.Amount, revised.WarningThresholdPercent));
        Assert.Equal((1_400m, 60), (keepsThreshold.Figures.Amount, keepsThreshold.WarningThresholdPercent));
    }

    [Fact]
    public async Task Budget_cannot_be_cut_below_what_is_committed()
    {
        var budget = await _api.NewBudgetAsync(1_000m);
        await _api.SubmittedAsync(budget, 700m);

        var problem = await (await _api.Client.PutJsonAsync($"/api/budgets/{budget.Id}", new ReviseBudgetRequest(600m, null))).ProblemAsync(HttpStatusCode.UnprocessableEntity);

        Assert.Equal("budget_below_committed", problem.Code());
        Assert.Equal("The budget cannot be set to 600.00; 700.00 is already reserved or spent.", problem.GetProperty("detail").GetString());
    }

    [Fact]
    public async Task Movements_explain_the_figures()
    {
        var budget = await _api.NewBudgetAsync(1_000m);
        var ordered = await _api.OrderedAsync(budget, 300m);
        var cancelled = await _api.SubmittedAsync(budget, 200m);
        await _api.PostAsync(cancelled.Id, "cancel", new { reason = "Not needed" });
        await _api.Client.PutJsonAsync($"/api/budgets/{budget.Id}", new ReviseBudgetRequest(1_200m, null));

        var movements = await _api.Client.GetOkAsync<PagedResult<BudgetMovementDto>>($"/api/budgets/{budget.Id}/movements");

        Assert.Equal(
            [
                (BudgetMovementKind.Allocated, 1_000m, (int?)null, 1_000m),
                (BudgetMovementKind.Reserved, 300m, ordered.Id, 700m),
                (BudgetMovementKind.Spent, 300m, ordered.Id, 700m),
                (BudgetMovementKind.Reserved, 200m, cancelled.Id, 500m),
                (BudgetMovementKind.Released, 200m, cancelled.Id, 700m),
                (BudgetMovementKind.Revised, 200m, null, 900m),
            ],
            movements.Items.Select(m => (m.Kind, m.Amount, m.RequisitionId, m.After.Available)));
    }

    [Fact]
    public async Task Movements_filter_by_kind_and_requisition()
    {
        var budget = await _api.NewBudgetAsync(1_000m);
        var first = await _api.SubmittedAsync(budget, 100m);
        await _api.SubmittedAsync(budget, 200m);

        var reserved = await _api.Client.GetOkAsync<PagedResult<BudgetMovementDto>>($"/api/budgets/{budget.Id}/movements?kind=Reserved");
        var forFirst = await _api.Client.GetOkAsync<PagedResult<BudgetMovementDto>>($"/api/budgets/{budget.Id}/movements?requisitionId={first.Id}");

        Assert.Equal(2, reserved.TotalCount);
        Assert.Equal(100m, Assert.Single(forFirst.Items).Amount);
        await (await _api.Client.GetAsync("/api/budgets/999999/movements")).ProblemAsync(HttpStatusCode.NotFound);
    }

    [Fact]
    public async Task List_filters_by_year_department_category_and_warning()
    {
        var department = await _api.CreateDepartmentAsync();
        var first = await _api.CreateCategoryAsync();
        var second = await _api.CreateCategoryAsync();
        var current = await _api.CreateBudgetAsync(department.Id, first.Id, 100m);
        var next = await _api.CreateBudgetAsync(department.Id, first.Id, 100m, year: 2026);
        var other = await _api.CreateBudgetAsync(department.Id, second.Id, 100m);
        await _api.SubmittedAsync(other, 90m);

        var all = await _api.Client.GetOkAsync<PagedResult<BudgetDto>>($"/api/budgets?departmentId={department.Id}");
        var thisYear = await _api.Client.GetOkAsync<PagedResult<BudgetDto>>($"/api/budgets?departmentId={department.Id}&financialYear=2025&categoryId={first.Id}");
        var warned = await _api.Client.GetOkAsync<PagedResult<BudgetDto>>($"/api/budgets?departmentId={department.Id}&thresholdReached=true");

        Assert.Equal(next.Id, all.Items[0].Id);
        Assert.Equal(3, all.TotalCount);
        Assert.Equal(current.Id, Assert.Single(thisYear.Items).Id);
        Assert.Equal(other.Id, Assert.Single(warned.Items).Id);
    }

    [Fact]
    public async Task Status_shows_budget_reserved_spent_and_available_per_department()
    {
        var department = await _api.CreateDepartmentAsync();
        var equipment = await _api.CreateCategoryAsync();
        var travel = await _api.CreateCategoryAsync();
        var equipmentBudget = await _api.CreateBudgetAsync(department.Id, equipment.Id, 10_000m);
        var travelBudget = await _api.CreateBudgetAsync(department.Id, travel.Id, 2_000m);
        await _api.OrderedAsync(equipmentBudget, 4_000m);
        await _api.SubmittedAsync(equipmentBudget, 1_000m);
        await _api.ApprovedAsync(travelBudget, 1_700m);

        var status = await _api.Client.GetOkAsync<BudgetStatusDto>($"/api/budgets/status?departmentId={department.Id}");

        Assert.Equal((2025, "2025/26", new DateOnly(2025, 4, 1), new DateOnly(2026, 3, 31), 95.9m), (status.FinancialYear, status.Label, status.StartDate, status.EndDate, status.YearElapsedPercent));
        Assert.Equal(new BudgetFiguresDto(12_000m, 2_700m, 4_000m, 5_300m, 55.8m), status.Totals);
        var row = Assert.Single(status.Departments);
        Assert.Equal(status.Totals, row.Totals);
        var byCategory = row.Categories.ToDictionary(c => c.CategoryId);
        Assert.Equal(new BudgetFiguresDto(10_000m, 1_000m, 4_000m, 5_000m, 50m), byCategory[equipment.Id].Figures);
        Assert.Equal((new BudgetFiguresDto(2_000m, 1_700m, 0m, 300m, 85m), true), (byCategory[travel.Id].Figures, byCategory[travel.Id].ThresholdReached));
    }

    [Fact]
    public async Task Status_of_a_year_without_budgets_is_empty()
    {
        var status = await _api.Client.GetOkAsync<BudgetStatusDto>("/api/budgets/status?financialYear=2030");

        Assert.Equal(("2030/31", 0m), (status.Label, status.YearElapsedPercent));
        Assert.Empty(status.Departments);
        Assert.Equal(new BudgetFiguresDto(0m, 0m, 0m, 0m, 0m), status.Totals);
    }

    [Fact]
    public async Task Invalid_queries_are_refused()
    {
        await (await _api.Client.GetAsync("/api/budgets?financialYear=1999")).ProblemAsync(HttpStatusCode.BadRequest);
        await (await _api.Client.GetAsync("/api/budgets/status?departmentId=0")).ProblemAsync(HttpStatusCode.BadRequest);
        Assert.Equal(HttpStatusCode.BadRequest, (await _api.Client.GetAsync("/api/budgets/1/movements?kind=Moved")).StatusCode);
        await (await _api.Client.GetAsync("/api/budgets/999999")).ProblemAsync(HttpStatusCode.NotFound);
    }
}
