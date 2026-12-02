using System.Net;
using BudgetGate.Application.Common;
using BudgetGate.Application.Requisitions;
using BudgetGate.Domain.Requisitions;
using BudgetGate.IntegrationTests.Infrastructure;

namespace BudgetGate.IntegrationTests;

public class RequisitionApiTests(ApiFactory factory) : IClassFixture<ApiFactory>
{
    private readonly TestApi _api = factory.Api("requester7");

    [Fact]
    public async Task Draft_is_created_with_its_lines()
    {
        var budget = await _api.NewBudgetAsync();
        var request = new CreateRequisitionRequest(
            budget.DepartmentId,
            null,
            "Monitors",
            "Second screens for the team",
            new DateOnly(2026, 4, 30),
            [TestApi.Line(budget.CategoryId, 4m, 189.99m, "Monitor"), TestApi.Line(budget.CategoryId, 4m, 12.5m, "Cable")]);

        var response = await _api.Client.PostJsonAsync("/api/requisitions", request);

        var draft = await response.ReadAsync<RequisitionDto>(HttpStatusCode.Created);
        Assert.Equal($"/api/requisitions/{draft.Id}", response.Headers.Location?.OriginalString);
        Assert.Equal((RequisitionStatus.Draft, 2025, "2025/26", "requester7", 809.96m), (draft.Status, draft.FinancialYear, draft.FinancialYearLabel, draft.RequestedBy, draft.Total));
        Assert.Equal(
            [new RequisitionLineDto(1, budget.CategoryId, budget.CategoryCode, "Monitor", 4m, 189.99m, 759.96m), new RequisitionLineDto(2, budget.CategoryId, budget.CategoryCode, "Cable", 4m, 12.5m, 50m)],
            draft.Lines);
        Assert.Equal([RequisitionStatus.Submitted, RequisitionStatus.Cancelled], draft.AllowedTransitions);
        Assert.Empty(draft.Reservations);
    }

    [Fact]
    public async Task Draft_can_be_raised_for_next_year()
    {
        var budget = await _api.NewBudgetAsync();

        var draft = await (await _api.PostRequisitionAsync(budget.DepartmentId, 2026)).ReadAsync<RequisitionDto>(HttpStatusCode.Created);

        Assert.Equal("2026/27", draft.FinancialYearLabel);
    }

    [Fact]
    public async Task Invalid_lines_are_reported_by_position()
    {
        var budget = await _api.NewBudgetAsync();

        var problem = await (await _api.PostRequisitionAsync(budget.DepartmentId, 2024, TestApi.Line(budget.CategoryId), TestApi.Line(budget.CategoryId, 0m))).ProblemAsync(HttpStatusCode.BadRequest);

        Assert.Equal(["Must be greater than 0."], problem.FieldErrors("lines[1].quantity"));
        Assert.Equal(["Must be between 2025 and 2026."], problem.FieldErrors("financialYear"));
    }

    [Fact]
    public async Task Unknown_department_or_category_is_not_found()
    {
        var budget = await _api.NewBudgetAsync();

        await (await _api.PostRequisitionAsync(999999)).ProblemAsync(HttpStatusCode.NotFound);
        var problem = await (await _api.PostRequisitionAsync(budget.DepartmentId, null, TestApi.Line(999999))).ProblemAsync(HttpStatusCode.NotFound);

        Assert.Equal("Category 999999 was not found.", problem.GetProperty("detail").GetString());
    }

    [Fact]
    public async Task Lines_can_be_added_changed_and_removed_while_draft()
    {
        var budget = await _api.NewBudgetAsync();
        var draft = await _api.DraftAgainstAsync(budget, 100m);

        var added = await (await _api.Client.PostJsonAsync($"/api/requisitions/{draft.Id}/lines", TestApi.Line(budget.CategoryId, 2m, 50m))).ReadAsync<RequisitionDto>();
        var changed = await (await _api.Client.PutJsonAsync($"/api/requisitions/{draft.Id}/lines/1", TestApi.Line(budget.CategoryId, 3m, 100m, "Changed"))).ReadAsync<RequisitionDto>();
        var removed = await (await _api.Client.DeleteAsync($"/api/requisitions/{draft.Id}/lines/2")).ReadAsync<RequisitionDto>();

        Assert.Equal((2, 200m), (added.Lines.Count, added.Total));
        Assert.Equal(("Changed", 400m), (changed.Lines[0].Description, changed.Total));
        Assert.Equal((1, 300m), (Assert.Single(removed.Lines).LineNumber, removed.Total));
    }

    [Fact]
    public async Task Unknown_line_is_not_found()
    {
        var budget = await _api.NewBudgetAsync();
        var draft = await _api.DraftAgainstAsync(budget, 100m);

        var problem = await (await _api.Client.DeleteAsync($"/api/requisitions/{draft.Id}/lines/5")).ProblemAsync(HttpStatusCode.NotFound);

        Assert.Equal("Requisition line 5 was not found.", problem.GetProperty("detail").GetString());
    }

    [Fact]
    public async Task Details_can_be_changed_while_draft()
    {
        var budget = await _api.NewBudgetAsync();
        var draft = await _api.DraftAgainstAsync(budget, 100m);

        var updated = await (await _api.Client.PutJsonAsync($"/api/requisitions/{draft.Id}", new UpdateRequisitionRequest("Desk chairs", "Ergonomic", null))).ReadAsync<RequisitionDto>();

        Assert.Equal(("Desk chairs", "Ergonomic"), (updated.Title, updated.Justification));
    }

    [Fact]
    public async Task Submitted_requisition_cannot_be_edited()
    {
        var budget = await _api.NewBudgetAsync();
        var submitted = await _api.SubmittedAsync(budget, 100m);

        var details = await (await _api.Client.PutJsonAsync($"/api/requisitions/{submitted.Id}", new UpdateRequisitionRequest("Other", null, null))).ProblemAsync(HttpStatusCode.UnprocessableEntity);
        var line = await (await _api.Client.PostJsonAsync($"/api/requisitions/{submitted.Id}/lines", TestApi.Line(budget.CategoryId))).ProblemAsync(HttpStatusCode.UnprocessableEntity);

        Assert.Equal(("requisition_not_draft", "requisition_not_draft"), (details.Code(), line.Code()));
    }

    [Fact]
    public async Task List_filters_and_shows_newest_first()
    {
        var budget = await _api.NewBudgetAsync();
        var small = await _api.DraftAgainstAsync(budget, 50m);
        var large = await _api.SubmittedAsync(budget, 5_000m);
        var other = await _api.As("requester8").DraftAgainstAsync(budget, 70m);
        var basePath = $"/api/requisitions?departmentId={budget.DepartmentId}";

        var all = await _api.Client.GetOkAsync<PagedResult<RequisitionSummaryDto>>(basePath);
        var submitted = await _api.Client.GetOkAsync<PagedResult<RequisitionSummaryDto>>($"{basePath}&status=Submitted");
        var mine = await _api.Client.GetOkAsync<PagedResult<RequisitionSummaryDto>>($"{basePath}&requestedBy=requester8");
        var cheap = await _api.Client.GetOkAsync<PagedResult<RequisitionSummaryDto>>($"{basePath}&minTotal=50&maxTotal=60");
        var today = await _api.Client.GetOkAsync<PagedResult<RequisitionSummaryDto>>($"{basePath}&createdFrom=2026-03-16&createdTo=2026-03-16&financialYear=2025");
        var yesterday = await _api.Client.GetOkAsync<PagedResult<RequisitionSummaryDto>>($"{basePath}&createdTo=2026-03-15");

        Assert.Equal([other.Id, large.Id, small.Id], all.Items.Select(r => r.Id));
        Assert.Equal((large.Id, 1, budget.DepartmentCode), (Assert.Single(submitted.Items).Id, submitted.Items[0].LineCount, submitted.Items[0].DepartmentCode));
        Assert.Equal(other.Id, Assert.Single(mine.Items).Id);
        Assert.Equal(small.Id, Assert.Single(cheap.Items).Id);
        Assert.Equal(3, today.TotalCount);
        Assert.Empty(yesterday.Items);
    }

    [Fact]
    public async Task List_searches_titles()
    {
        var budget = await _api.NewBudgetAsync();
        var title = TestApi.UniqueCode("Title ");
        var draft = await (await _api.Client.PostJsonAsync("/api/requisitions", new CreateRequisitionRequest(budget.DepartmentId, null, title, null, null, null))).ReadAsync<RequisitionDto>(HttpStatusCode.Created);

        var found = await _api.Client.GetOkAsync<PagedResult<RequisitionSummaryDto>>($"/api/requisitions?search={title[6..].ToLowerInvariant()}");

        Assert.Equal(draft.Id, Assert.Single(found.Items).Id);
    }

    [Fact]
    public async Task Invalid_list_query_is_refused()
    {
        var problem = await (await _api.Client.GetAsync("/api/requisitions?minTotal=10&maxTotal=5&createdFrom=2026-03-10&createdTo=2026-03-01")).ProblemAsync(HttpStatusCode.BadRequest);

        Assert.NotEmpty(problem.FieldErrors("maxTotal"));
        Assert.NotEmpty(problem.FieldErrors("createdTo"));
    }

    [Fact]
    public async Task Unknown_requisition_is_not_found()
    {
        await (await _api.Client.GetAsync("/api/requisitions/999999")).ProblemAsync(HttpStatusCode.NotFound);
        await (await _api.PostAsync(999999, "submit")).ProblemAsync(HttpStatusCode.NotFound);
        await (await _api.Client.GetAsync("/api/requisitions/999999/budget-check")).ProblemAsync(HttpStatusCode.NotFound);
    }
}
