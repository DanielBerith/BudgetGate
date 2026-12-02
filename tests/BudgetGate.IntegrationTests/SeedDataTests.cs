using BudgetGate.Application.Budgets;
using BudgetGate.Application.Common;
using BudgetGate.Application.Reference;
using BudgetGate.Application.Requisitions;
using BudgetGate.Domain.Budgets;
using BudgetGate.Domain.Requisitions;
using BudgetGate.IntegrationTests.Infrastructure;

namespace BudgetGate.IntegrationTests;

/// <summary>The seed data at the test clock's date, 16 March 2026, which falls in financial year 2025/26.</summary>
public class SeedDataTests(SeededApiFactory factory) : IClassFixture<SeededApiFactory>
{
    private readonly TestApi _api = factory.Api();

    private async Task<IReadOnlyList<RequisitionSummaryDto>> RequisitionsAsync() =>
        (await _api.Client.GetOkAsync<PagedResult<RequisitionSummaryDto>>("/api/requisitions?pageSize=100")).Items;

    private async Task<int> RequisitionIdAsync(string title) =>
        Assert.Single(await RequisitionsAsync(), r => r.Title == title).Id;

    [Fact]
    public async Task Seed_has_requisitions_in_every_status()
    {
        var requisitions = await RequisitionsAsync();

        Assert.Equal(11, requisitions.Count);
        Assert.Equal(
            [(RequisitionStatus.Draft, 4), (RequisitionStatus.Submitted, 2), (RequisitionStatus.Approved, 1), (RequisitionStatus.Ordered, 2), (RequisitionStatus.Rejected, 1), (RequisitionStatus.Cancelled, 1)],
            Enum.GetValues<RequisitionStatus>().Select(s => (s, requisitions.Count(r => r.Status == s))));
    }

    [Fact]
    public async Task Budget_status_adds_up_the_year()
    {
        var status = await _api.Client.GetOkAsync<BudgetStatusDto>("/api/budgets/status");

        Assert.Equal("2025/26", status.Label);
        Assert.Equal(new BudgetFiguresDto(172_000m, 65_390m, 11_150m, 95_460m, 44.5m), status.Totals);
        Assert.Equal(["FAC", "IT", "MKT", "OPS"], status.Departments.Select(d => d.DepartmentCode));
    }

    [Fact]
    public async Task Two_budgets_reached_their_warning_threshold()
    {
        var warned = await _api.Client.GetOkAsync<PagedResult<BudgetDto>>("/api/budgets?thresholdReached=true");

        Assert.Equal([("IT", "EQUIP", 80m), ("MKT", "TRAVEL", 85m)], warned.Items.Select(b => (b.DepartmentCode, b.CategoryCode, b.Figures.PercentUsed)));
        Assert.Equal(2, factory.Events.Received<BudgetThresholdReached>().Count);
    }

    [Fact]
    public async Task Approvals_were_made_by_someone_other_than_the_requester()
    {
        var approvals = factory.Events.Received<RequisitionApproved>();

        Assert.Equal(4, approvals.Count);
        Assert.All(approvals, a => Assert.Equal("approver1", a.ApprovedBy));
        Assert.All(approvals, a => Assert.StartsWith("requester", a.SubmittedBy, StringComparison.Ordinal));
    }

    [Fact]
    public async Task Draft_that_the_budget_cannot_cover_fails_its_check()
    {
        var check = await _api.Client.GetOkAsync<BudgetCheckDto>($"/api/requisitions/{await RequisitionIdAsync("Client visit travel")}/budget-check");

        Assert.Equal((false, 800m), (check.Passes, check.TotalShortfall));
    }

    [Fact]
    public async Task Draft_for_a_category_without_budget_and_a_draft_that_passes()
    {
        var noBudget = await _api.Client.GetOkAsync<BudgetCheckDto>($"/api/requisitions/{await RequisitionIdAsync("Site visit travel")}/budget-check");
        var passes = await _api.Client.GetOkAsync<BudgetCheckDto>($"/api/requisitions/{await RequisitionIdAsync("Cleaning supplies")}/budget-check");

        Assert.False(Assert.Single(noBudget.Lines).HasBudget);
        Assert.True(passes.Passes);
    }

    [Fact]
    public async Task Draft_with_a_switched_off_category_cannot_be_submitted()
    {
        var problem = await (await _api.PostAsync(await RequisitionIdAsync("Workshop chairs"), "submit")).ProblemAsync(System.Net.HttpStatusCode.UnprocessableEntity);

        Assert.Equal("category_inactive", problem.Code());
    }

    [Fact]
    public async Task Next_year_already_has_a_reservation()
    {
        var status = await _api.Client.GetOkAsync<BudgetStatusDto>("/api/budgets/status?financialYear=2026");

        Assert.Equal(new BudgetFiguresDto(55_000m, 14_000m, 0m, 41_000m, 25.5m), status.Totals);
    }

    [Fact]
    public async Task Archive_unit_and_furniture_are_switched_off()
    {
        var departments = await _api.Client.GetOkAsync<PagedResult<ReferenceItemDto>>("/api/departments?isActive=false");
        var categories = await _api.Client.GetOkAsync<PagedResult<ReferenceItemDto>>("/api/categories?isActive=false");

        Assert.Equal("ARC", Assert.Single(departments.Items).Code);
        Assert.Equal("FURN", Assert.Single(categories.Items).Code);
    }

    [Fact]
    public async Task Orders_carry_order_numbers()
    {
        var ordered = (await RequisitionsAsync()).Where(r => r.Status == RequisitionStatus.Ordered).ToList();

        Assert.All(ordered, r => Assert.Equal($"PO-2025-{r.Id:00000}", r.OrderNumber));
    }
}
