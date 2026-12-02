using System.Net;
using BudgetGate.Application.Requisitions;
using BudgetGate.Domain.Requisitions;
using BudgetGate.IntegrationTests.Infrastructure;

namespace BudgetGate.IntegrationTests;

public class DecisionApiTests(ApiFactory factory) : IClassFixture<ApiFactory>
{
    private readonly TestApi _api = factory.Api("requester1");
    private readonly TestApi _approver = factory.Api("approver1");

    [Fact]
    public async Task Approval_by_someone_else_is_recorded_and_dispatched()
    {
        var budget = await _api.NewBudgetAsync();
        var submitted = await _api.SubmittedAsync(budget, 1_250m);

        var approved = await (await _approver.PostAsync(submitted.Id, "approve", new ApproveRequisitionRequest("Within plan"))).ReadAsync<RequisitionDto>();

        Assert.Equal((RequisitionStatus.Approved, "approver1", "Within plan"), (approved.Status, approved.ApprovedBy, approved.ApprovalComment));
        Assert.Equal([RequisitionStatus.Ordered, RequisitionStatus.Cancelled], approved.AllowedTransitions);
        var dispatched = Assert.Single(factory.Events.Received<RequisitionApproved>(), e => e.RequisitionId == submitted.Id);
        Assert.Equal((budget.DepartmentId, 2025, 1_250m, "requester1", "approver1"), (dispatched.DepartmentId, dispatched.FinancialYear, dispatched.Total, dispatched.SubmittedBy, dispatched.ApprovedBy));
    }

    [Fact]
    public async Task Approval_needs_no_body()
    {
        var budget = await _api.NewBudgetAsync();
        var submitted = await _api.SubmittedAsync(budget, 100m);

        var approved = await (await _approver.PostAsync(submitted.Id, "approve")).ReadAsync<RequisitionDto>();

        Assert.Null(approved.ApprovalComment);
    }

    [Fact]
    public async Task Submitter_cannot_approve_their_own_requisition()
    {
        var budget = await _api.NewBudgetAsync();
        var submitted = await _api.SubmittedAsync(budget, 100m);

        var problem = await (await _api.PostAsync(submitted.Id, "approve")).ProblemAsync(HttpStatusCode.UnprocessableEntity);

        Assert.Equal("self_approval", problem.Code());
        Assert.DoesNotContain(factory.Events.Received<RequisitionApproved>(), e => e.RequisitionId == submitted.Id);
    }

    [Fact]
    public async Task Draft_cannot_be_approved()
    {
        var budget = await _api.NewBudgetAsync();
        var draft = await _api.DraftAgainstAsync(budget, 100m);

        await (await _approver.PostAsync(draft.Id, "approve")).ProblemAsync(HttpStatusCode.Conflict);
    }

    [Fact]
    public async Task Rejection_releases_the_money()
    {
        var budget = await _api.NewBudgetAsync(1_000m);
        var submitted = await _api.SubmittedAsync(budget, 800m);

        var rejected = await (await _approver.PostAsync(submitted.Id, "reject", new ReasonRequest("Use the existing stock"))).ReadAsync<RequisitionDto>();

        Assert.Equal((RequisitionStatus.Rejected, "approver1", "Use the existing stock"), (rejected.Status, rejected.RejectedBy, rejected.RejectionReason));
        Assert.Equal((0m, 1_000m), ((await _api.GetBudgetAsync(budget.Id)).Figures.Reserved, (await _api.GetBudgetAsync(budget.Id)).Figures.Available));
    }

    [Fact]
    public async Task Rejection_needs_a_reason()
    {
        var budget = await _api.NewBudgetAsync();
        var submitted = await _api.SubmittedAsync(budget, 100m);

        var problem = await (await _approver.PostAsync(submitted.Id, "reject", new ReasonRequest(" "))).ProblemAsync(HttpStatusCode.BadRequest);

        Assert.Equal(["Required."], problem.FieldErrors("reason"));
    }

    [Fact]
    public async Task Cancelling_releases_money_held_by_submitted_and_approved_requisitions()
    {
        var budget = await _api.NewBudgetAsync(1_000m);
        var submitted = await _api.SubmittedAsync(budget, 300m);
        var approved = await _api.ApprovedAsync(budget, 400m);
        var draft = await _api.DraftAgainstAsync(budget, 100m);

        foreach (var id in new[] { submitted.Id, approved.Id, draft.Id })
        {
            var cancelled = await (await _api.PostAsync(id, "cancel", new ReasonRequest("Plans changed"))).ReadAsync<RequisitionDto>();
            Assert.Equal((RequisitionStatus.Cancelled, "requester1", "Plans changed"), (cancelled.Status, cancelled.CancelledBy, cancelled.CancellationReason));
        }

        Assert.Equal(1_000m, (await _api.GetBudgetAsync(budget.Id)).Figures.Available);
    }

    [Fact]
    public async Task Order_turns_the_reservation_into_spend()
    {
        var budget = await _api.NewBudgetAsync(1_000m);
        var approved = await _api.ApprovedAsync(budget, 600m);

        var ordered = await (await _api.As("buyer1").PostAsync(approved.Id, "order")).ReadAsync<RequisitionDto>();

        Assert.Equal((RequisitionStatus.Ordered, $"PO-2025-{approved.Id:00000}", "buyer1"), (ordered.Status, ordered.OrderNumber, ordered.OrderedBy));
        Assert.Empty(ordered.AllowedTransitions);
        var figures = (await _api.GetBudgetAsync(budget.Id)).Figures;
        Assert.Equal((0m, 600m, 400m), (figures.Reserved, figures.Spent, figures.Available));
    }

    [Fact]
    public async Task Only_approved_requisitions_become_orders()
    {
        var budget = await _api.NewBudgetAsync();
        var submitted = await _api.SubmittedAsync(budget, 100m);

        await (await _api.PostAsync(submitted.Id, "order")).ProblemAsync(HttpStatusCode.Conflict);
        Assert.Equal(0m, (await _api.GetBudgetAsync(budget.Id)).Figures.Spent);
    }

    [Fact]
    public async Task Ordered_requisition_cannot_be_cancelled()
    {
        var budget = await _api.NewBudgetAsync();
        var ordered = await _api.OrderedAsync(budget, 100m);

        var problem = await (await _api.PostAsync(ordered.Id, "cancel", new ReasonRequest("Too late"))).ProblemAsync(HttpStatusCode.Conflict);

        Assert.Equal("Requisition cannot move from Ordered to Cancelled.", problem.GetProperty("detail").GetString());
        Assert.Equal(100m, (await _api.GetBudgetAsync(budget.Id)).Figures.Spent);
    }

    [Fact]
    public async Task Released_money_can_be_reserved_again()
    {
        var budget = await _api.NewBudgetAsync(1_000m);
        var first = await _api.SubmittedAsync(budget, 1_000m);
        await _approver.PostAsync(first.Id, "reject", new ReasonRequest("Too much"));

        var second = await _api.SubmittedAsync(budget, 1_000m);

        Assert.Equal(RequisitionStatus.Submitted, second.Status);
    }
}
