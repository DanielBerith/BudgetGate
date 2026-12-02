using System.Net;
using System.Text.Json;
using BudgetGate.Application.Budgets;
using BudgetGate.Application.Requisitions;
using BudgetGate.Domain.Budgets;
using BudgetGate.Domain.Requisitions;
using BudgetGate.IntegrationTests.Infrastructure;

namespace BudgetGate.IntegrationTests;

public class SubmissionApiTests(ApiFactory factory) : IClassFixture<ApiFactory>
{
    private readonly TestApi _api = factory.Api();

    [Fact]
    public async Task Submitting_reserves_the_money()
    {
        var budget = await _api.NewBudgetAsync(10_000m);

        var submitted = await _api.SubmittedAsync(budget, 2_500m);

        Assert.Equal((RequisitionStatus.Submitted, "requester1"), (submitted.Status, submitted.SubmittedBy));
        Assert.Equal(new ReservationDto(budget.Id, budget.CategoryId, budget.CategoryCode, 2_500m), Assert.Single(submitted.Reservations));
        Assert.Equal(new BudgetFiguresDto(10_000m, 2_500m, 0m, 7_500m, 25m), (await _api.GetBudgetAsync(budget.Id)).Figures);
    }

    [Fact]
    public async Task Lines_in_several_categories_reserve_in_each_budget()
    {
        var department = await _api.CreateDepartmentAsync();
        var first = await _api.CreateCategoryAsync();
        var second = await _api.CreateCategoryAsync();
        var firstBudget = await _api.CreateBudgetAsync(department.Id, first.Id, 1_000m);
        var secondBudget = await _api.CreateBudgetAsync(department.Id, second.Id, 1_000m);
        var draft = await _api.DraftAsync(department.Id, TestApi.Line(first.Id, 2m, 100m), TestApi.Line(second.Id, 1m, 300m), TestApi.Line(first.Id, 1m, 50m));

        var submitted = await _api.SubmitAsync(draft.Id);

        Assert.Equal([(firstBudget.Id, 250m), (secondBudget.Id, 300m)], submitted.Reservations.Select(r => (r.BudgetId, r.Amount)));
        Assert.Equal((750m, 700m), ((await _api.GetBudgetAsync(firstBudget.Id)).Figures.Available, (await _api.GetBudgetAsync(secondBudget.Id)).Figures.Available));
    }

    [Fact]
    public async Task Budget_check_shows_the_comparison_without_reserving()
    {
        var budget = await _api.NewBudgetAsync(1_000m);
        var draft = await _api.DraftAgainstAsync(budget, 1_200m);

        var check = await _api.Client.GetOkAsync<BudgetCheckDto>($"/api/requisitions/{draft.Id}/budget-check");

        Assert.Equal((false, 1_200m, 200m, "2025/26"), (check.Passes, check.TotalRequested, check.TotalShortfall, check.FinancialYearLabel));
        Assert.Equal(new BudgetCheckLineDto(budget.CategoryId, budget.CategoryCode, "Category", 1_200m, budget.Id, 1_000m, 200m, true, false), Assert.Single(check.Lines));
        Assert.Equal(0m, (await _api.GetBudgetAsync(budget.Id)).Figures.Reserved);
    }

    [Fact]
    public async Task Submission_beyond_the_available_money_is_refused_with_the_check()
    {
        var budget = await _api.NewBudgetAsync(1_000m);
        await _api.SubmittedAsync(budget, 600m);
        var draft = await _api.DraftAgainstAsync(budget, 500m);

        var problem = await (await _api.PostAsync(draft.Id, "submit")).ProblemAsync(HttpStatusCode.UnprocessableEntity);

        Assert.Equal("budget_check_failed", problem.Code());
        Assert.Equal($"The budget check failed: {budget.CategoryCode} needs 500.00 but only 400.00 is available.", problem.GetProperty("detail").GetString());
        var line = problem.GetProperty("budgetCheck").GetProperty("lines")[0];
        Assert.Equal((500m, 400m, 100m), (line.GetProperty("requested").GetDecimal(), line.GetProperty("available").GetDecimal(), line.GetProperty("shortfall").GetDecimal()));
        Assert.Equal(RequisitionStatus.Draft, (await _api.GetRequisitionAsync(draft.Id)).Status);
    }

    [Fact]
    public async Task Nothing_is_reserved_unless_every_category_is_covered()
    {
        var department = await _api.CreateDepartmentAsync();
        var covered = await _api.CreateCategoryAsync();
        var missing = await _api.CreateCategoryAsync();
        var budget = await _api.CreateBudgetAsync(department.Id, covered.Id, 1_000m);
        var draft = await _api.DraftAsync(department.Id, TestApi.Line(covered.Id, 1m, 100m), TestApi.Line(missing.Id, 1m, 100m));

        var problem = await (await _api.PostAsync(draft.Id, "submit")).ProblemAsync(HttpStatusCode.UnprocessableEntity);

        Assert.Equal($"The budget check failed: {missing.Code} has no budget for 2025/26.", problem.GetProperty("detail").GetString());
        var lines = problem.GetProperty("budgetCheck").GetProperty("lines").EnumerateArray().ToList();
        Assert.Equal([true, false], lines.Select(l => l.GetProperty("hasBudget").GetBoolean()));
        Assert.Equal(0m, (await _api.GetBudgetAsync(budget.Id)).Figures.Reserved);
    }

    [Fact]
    public async Task All_the_available_money_can_be_reserved_and_no_more()
    {
        var budget = await _api.NewBudgetAsync(1_000m);

        await _api.SubmittedAsync(budget, 1_000m);
        var next = await _api.DraftAgainstAsync(budget, 0.01m);

        await (await _api.PostAsync(next.Id, "submit")).ProblemAsync(HttpStatusCode.UnprocessableEntity);
        Assert.Equal(0m, (await _api.GetBudgetAsync(budget.Id)).Figures.Available);
    }

    [Fact]
    public async Task Empty_draft_cannot_be_submitted()
    {
        var budget = await _api.NewBudgetAsync();
        var draft = await _api.DraftAsync(budget.DepartmentId);

        Assert.Equal("empty_requisition", (await (await _api.PostAsync(draft.Id, "submit")).ProblemAsync(HttpStatusCode.UnprocessableEntity)).Code());
    }

    [Fact]
    public async Task Submitting_twice_is_an_invalid_transition()
    {
        var budget = await _api.NewBudgetAsync();
        var submitted = await _api.SubmittedAsync(budget, 100m);

        var problem = await (await _api.PostAsync(submitted.Id, "submit")).ProblemAsync(HttpStatusCode.Conflict);

        Assert.Equal("invalid_status_transition", problem.Code());
        Assert.Equal(100m, (await _api.GetBudgetAsync(budget.Id)).Figures.Reserved);
    }

    [Fact]
    public async Task Next_year_requisition_reserves_next_year_money()
    {
        var budget = await _api.NewBudgetAsync(1_000m);
        var nextYear = await _api.CreateBudgetAsync(budget.DepartmentId, budget.CategoryId, 5_000m, year: 2026);
        var draft = await (await _api.PostRequisitionAsync(budget.DepartmentId, 2026, TestApi.Line(budget.CategoryId, 1m, 3_000m))).ReadAsync<RequisitionDto>(HttpStatusCode.Created);

        var submitted = await _api.SubmitAsync(draft.Id);

        Assert.Equal(nextYear.Id, Assert.Single(submitted.Reservations).BudgetId);
        Assert.Equal((0m, 3_000m), ((await _api.GetBudgetAsync(budget.Id)).Figures.Reserved, (await _api.GetBudgetAsync(nextYear.Id)).Figures.Reserved));
    }

    [Fact]
    public async Task Reaching_the_threshold_dispatches_one_warning()
    {
        var budget = await _api.NewBudgetAsync(1_000m, threshold: 75);

        await _api.SubmittedAsync(budget, 700m);
        await _api.SubmittedAsync(budget, 100m);
        await _api.SubmittedAsync(budget, 100m);

        var warning = Assert.Single(factory.Events.Received<BudgetThresholdReached>(), e => e.BudgetId == budget.Id);
        Assert.Equal((budget.DepartmentId, budget.CategoryId, 2025, 1_000m, 800m, 80m, 75), (warning.DepartmentId, warning.CategoryId, warning.FinancialYear, warning.Amount, warning.Committed, warning.PercentUsed, warning.ThresholdPercent));
        Assert.True((await _api.GetBudgetAsync(budget.Id)).ThresholdReached);
    }

    [Fact]
    public async Task Refused_submission_dispatches_no_warning()
    {
        var budget = await _api.NewBudgetAsync(1_000m);
        var draft = await _api.DraftAgainstAsync(budget, 1_500m);

        await _api.PostAsync(draft.Id, "submit");

        Assert.DoesNotContain(factory.Events.Received<BudgetThresholdReached>(), e => e.BudgetId == budget.Id);
    }

    [Fact]
    public async Task Budget_check_failure_body_uses_camel_case()
    {
        var budget = await _api.NewBudgetAsync(10m);
        var draft = await _api.DraftAgainstAsync(budget, 20m);

        var problem = await (await _api.PostAsync(draft.Id, "submit")).ProblemAsync(HttpStatusCode.UnprocessableEntity);

        Assert.Equal(JsonValueKind.Object, problem.GetProperty("budgetCheck").ValueKind);
        Assert.Equal(draft.Id, problem.GetProperty("budgetCheck").GetProperty("requisitionId").GetInt32());
    }
}
