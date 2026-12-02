using System.Net;
using BudgetGate.Application.Common;
using BudgetGate.Application.Budgets;
using BudgetGate.Domain.Budgets;
using BudgetGate.Infrastructure.Persistence;
using BudgetGate.IntegrationTests.Infrastructure;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace BudgetGate.IntegrationTests;

public class ConcurrencyTests(ApiFactory factory) : IClassFixture<ApiFactory>
{
    private readonly TestApi _api = factory.Api();

    [Fact]
    public async Task Simultaneous_submissions_never_reserve_more_than_the_budget()
    {
        var budget = await _api.NewBudgetAsync(1_000m);
        var drafts = new List<int>();
        for (var i = 0; i < 6; i++)
        {
            drafts.Add((await _api.DraftAgainstAsync(budget, 300m)).Id);
        }

        var responses = await Task.WhenAll(drafts.Select(id => _api.PostAsync(id, "submit")));

        Assert.Equal(3, responses.Count(r => r.StatusCode == HttpStatusCode.OK));
        Assert.Equal(3, responses.Count(r => r.StatusCode == HttpStatusCode.UnprocessableEntity));
        var figures = (await _api.GetBudgetAsync(budget.Id)).Figures;
        Assert.Equal((900m, 100m), (figures.Reserved, figures.Available));
        Assert.Single(factory.Events.Received<BudgetThresholdReached>(), e => e.BudgetId == budget.Id);
    }

    [Fact]
    public async Task Every_reservation_is_in_the_ledger_once()
    {
        var budget = await _api.NewBudgetAsync(10_000m);
        var drafts = new List<int>();
        for (var i = 0; i < 5; i++)
        {
            drafts.Add((await _api.DraftAgainstAsync(budget, 100m * (i + 1))).Id);
        }

        await Task.WhenAll(drafts.Select(id => _api.PostAsync(id, "submit")));

        var movements = await _api.Client.GetOkAsync<PagedResult<BudgetMovementDto>>($"/api/budgets/{budget.Id}/movements?kind=Reserved");
        Assert.Equal(drafts.Order(), movements.Items.Select(m => m.RequisitionId!.Value).Order());
        Assert.Equal(1_500m, (await _api.GetBudgetAsync(budget.Id)).Figures.Reserved);
    }

    [Fact]
    public async Task Revision_and_submission_at_the_same_time_both_succeed()
    {
        var budget = await _api.NewBudgetAsync(1_000m);
        var draft = await _api.DraftAgainstAsync(budget, 500m);

        var results = await Task.WhenAll(
            _api.PostAsync(draft.Id, "submit"),
            _api.Client.PutJsonAsync($"/api/budgets/{budget.Id}", new ReviseBudgetRequest(2_000m, null)));

        Assert.All(results, r => Assert.Equal(HttpStatusCode.OK, r.StatusCode));
        Assert.Equal(new BudgetFiguresDto(2_000m, 500m, 0m, 1_500m, 25m), (await _api.GetBudgetAsync(budget.Id)).Figures);
    }

    [Fact]
    public async Task Saving_a_stale_copy_of_a_budget_is_a_conflict()
    {
        var budget = await _api.NewBudgetAsync(1_000m);
        await using var firstScope = factory.Services.CreateAsyncScope();
        await using var secondScope = factory.Services.CreateAsyncScope();
        var first = firstScope.ServiceProvider.GetRequiredService<AppDbContext>();
        var second = secondScope.ServiceProvider.GetRequiredService<AppDbContext>();
        var firstCopy = await first.Budgets.SingleAsync(b => b.Id == budget.Id);
        var secondCopy = await second.Budgets.SingleAsync(b => b.Id == budget.Id);

        firstCopy.Reserve(1, 800m, factory.Time.GetUtcNow());
        await first.SaveChangesAsync();
        secondCopy.Reserve(2, 800m, factory.Time.GetUtcNow());

        await Assert.ThrowsAsync<ConcurrencyConflictException>(() => second.SaveChangesAsync());
        Assert.Equal(800m, (await _api.GetBudgetAsync(budget.Id)).Figures.Reserved);
    }

    [Fact]
    public async Task Every_reservation_increases_the_budget_version()
    {
        var budget = await _api.NewBudgetAsync();
        var before = await factory.WithDbContextAsync(db => db.Budgets.Where(b => b.Id == budget.Id).Select(b => b.Version).SingleAsync());

        await _api.SubmittedAsync(budget, 100m);

        var after = await factory.WithDbContextAsync(db => db.Budgets.Where(b => b.Id == budget.Id).Select(b => b.Version).SingleAsync());
        Assert.Equal(before + 1, after);
    }
}

/// <summary>Moves the clock past 31 March 2026, the end of financial year 2025.</summary>
public class YearEndTests(ApiFactory factory) : IClassFixture<ApiFactory>
{
    [Fact]
    public async Task After_the_year_ends_its_budgets_and_drafts_are_closed_but_approved_work_can_finish()
    {
        var api = factory.Api();
        var budget = await api.NewBudgetAsync(1_000m);
        var approved = await api.ApprovedAsync(budget, 400m);
        var draft = await api.DraftAgainstAsync(budget, 100m);

        factory.Time.Advance(TimeSpan.FromDays(17));

        var revise = await (await api.Client.PutJsonAsync($"/api/budgets/{budget.Id}", new ReviseBudgetRequest(2_000m, null))).ProblemAsync(HttpStatusCode.UnprocessableEntity);
        var submit = await (await api.PostAsync(draft.Id, "submit")).ProblemAsync(HttpStatusCode.UnprocessableEntity);
        var newBudget = await (await api.PostBudgetAsync(budget.DepartmentId, budget.CategoryId, 100m, year: 2025)).ProblemAsync(HttpStatusCode.BadRequest);
        var ordered = await (await api.As("buyer1").PostAsync(approved.Id, "order")).ReadAsync<Application.Requisitions.RequisitionDto>();
        var status = await api.Client.GetOkAsync<BudgetStatusDto>("/api/budgets/status");
        var last = await api.Client.GetOkAsync<BudgetStatusDto>("/api/budgets/status?financialYear=2025");

        Assert.Equal(("financial_year_ended", "financial_year_ended"), (revise.Code(), submit.Code()));
        Assert.Equal(["Must be between 2026 and 2027."], newBudget.FieldErrors("financialYear"));
        Assert.Equal(Domain.Requisitions.RequisitionStatus.Ordered, ordered.Status);
        Assert.Equal((2026, 0.5m), (status.FinancialYear, status.YearElapsedPercent));
        Assert.Equal((100m, 400m), (last.YearElapsedPercent, last.Totals.Spent));
    }
}
