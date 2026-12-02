using System.Globalization;
using System.Net;
using BudgetGate.Application.Audit;
using BudgetGate.Application.Common;
using BudgetGate.Application.Reference;
using BudgetGate.Domain.Auditing;
using BudgetGate.IntegrationTests.Infrastructure;

namespace BudgetGate.IntegrationTests;

public class AuditApiTests(ApiFactory factory) : IClassFixture<ApiFactory>
{
    private readonly TestApi _api = factory.Api("requester1");

    private Task<PagedResult<AuditEntryDto>> AuditAsync(string query) =>
        _api.Client.GetOkAsync<PagedResult<AuditEntryDto>>($"/api/audit?{query}");

    private async Task<int> CountAsync(string query) => (await AuditAsync($"{query}&pageSize=1")).TotalCount;

    private static string Id(int id) => id.ToString(CultureInfo.InvariantCulture);

    [Fact]
    public async Task Every_status_change_of_a_requisition_is_audited_with_its_actor()
    {
        var budget = await _api.NewBudgetAsync();
        var ordered = await _api.OrderedAsync(budget, 100m);

        var entries = (await AuditAsync($"entityType=Requisition&entityId={Id(ordered.Id)}&pageSize=100")).Items;

        Assert.Contains(entries, e => e.Summary == "Requisition created" && e.Actor == "requester1");
        Assert.Contains(entries, e => e.Summary == "Status changed from Draft to Submitted" && e.Actor == "requester1");
        Assert.Contains(entries, e => e.Summary == "Status changed from Submitted to Approved" && e.Actor == "approver1");
        Assert.Contains(entries, e => e.Summary == "Status changed from Approved to Ordered" && e.Actor == "buyer1");
    }

    [Fact]
    public async Task Budget_movements_are_audited()
    {
        var budget = await _api.NewBudgetAsync();
        var before = await CountAsync("entityType=BudgetMovement&action=Created");

        await _api.SubmittedAsync(budget, 100m);

        Assert.Equal(before + 1, await CountAsync("entityType=BudgetMovement&action=Created"));
        var change = Assert.Single((await AuditAsync($"entityType=Budget&entityId={Id(budget.Id)}&action=Updated")).Items);
        var reserved = change.Changes.GetProperty("Reserved");
        Assert.Equal((0m, 100m), (reserved.GetProperty("from").GetDecimal(), reserved.GetProperty("to").GetDecimal()));
    }

    [Fact]
    public async Task Refused_submission_leaves_no_audit_entries()
    {
        var budget = await _api.NewBudgetAsync(100m);
        var draft = await _api.DraftAgainstAsync(budget, 500m);
        var before = await CountAsync("action=Updated");

        await _api.PostAsync(draft.Id, "submit");

        Assert.Equal(before, await CountAsync("action=Updated"));
    }

    [Fact]
    public async Task Removed_lines_are_audited_as_deleted()
    {
        var budget = await _api.NewBudgetAsync();
        var draft = await _api.DraftAsync(budget.DepartmentId, TestApi.Line(budget.CategoryId), TestApi.Line(budget.CategoryId));
        var before = await CountAsync("entityType=RequisitionLine&action=Deleted");

        await _api.Client.DeleteAsync($"/api/requisitions/{draft.Id}/lines/1");

        Assert.Equal(before + 1, await CountAsync("entityType=RequisitionLine&action=Deleted"));
    }

    [Fact]
    public async Task Audit_filters_by_actor()
    {
        var budget = await _api.NewBudgetAsync();
        var submitted = await _api.SubmittedAsync(budget, 100m);
        await _api.As("auditor-check").PostAsync(submitted.Id, "reject", new { reason = "Check" });

        var entries = (await AuditAsync("actor=auditor-check")).Items;

        Assert.Equal(
            [("Budget", AuditAction.Updated), ("BudgetMovement", AuditAction.Created), ("Requisition", AuditAction.Updated)],
            entries.Select(e => (e.EntityType, e.Action)).Order());
    }

    [Fact]
    public async Task Requests_without_an_actor_are_recorded_as_anonymous()
    {
        var client = factory.CreateClient();
        var department = await (await client.PostJsonAsync("/api/departments", new CreateReferenceItemRequest(TestApi.UniqueCode("D"), "Anonymous")))
            .ReadAsync<ReferenceItemDto>(HttpStatusCode.Created);

        Assert.Equal("anonymous", Assert.Single((await AuditAsync($"entityType=Department&entityId={Id(department.Id)}")).Items).Actor);
    }
}
