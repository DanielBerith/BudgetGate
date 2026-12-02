using BudgetGate.Domain.Budgets;
using BudgetGate.Domain.Common;
using BudgetGate.Domain.Requisitions;
using static BudgetGate.UnitTests.TestData;

namespace BudgetGate.UnitTests.Domain;

public class RequisitionLineTests
{
    [Fact]
    public void New_requisition_is_an_empty_draft()
    {
        var requisition = new Requisition(Operations, Year, "  Laptops  ", " ", new DateOnly(2026, 4, 1), " requester1 ", Now);

        Assert.Equal((RequisitionStatus.Draft, "Laptops", (string?)null, "requester1", 0m), (requisition.Status, requisition.Title, requisition.Justification, requisition.RequestedBy, requisition.Total));
        Assert.Equal([RequisitionStatus.Submitted, RequisitionStatus.Cancelled], requisition.AllowedTransitions);
    }

    [Fact]
    public void Title_is_required()
    {
        Assert.Equal("Title is required.", Assert.Throws<BusinessRuleException>(() => new Requisition(Operations, Year, " ", null, null, "requester1", Now)).Message);
    }

    [Fact]
    public void Lines_are_numbered_and_add_up()
    {
        var requisition = Draft(lines: [Line(quantity: 3m, unitPrice: 1_450m), Line(Travel, 2.5m, 19.99m)]);

        Assert.Equal([(1, 4_350m), (2, 49.98m)], requisition.Lines.Select(l => (l.LineNumber, l.Amount)));
        Assert.Equal(4_399.98m, requisition.Total);
    }

    [Theory]
    [InlineData(2.5, 19.99, 49.98)]
    [InlineData(0.01, 0.01, 0.00)]
    [InlineData(3, 33.33, 99.99)]
    [InlineData(0.5, 0.05, 0.03)]
    public void Line_amount_is_rounded_to_cents(decimal quantity, decimal unitPrice, decimal amount)
    {
        Assert.Equal(amount, RequisitionLine.AmountFor(quantity, unitPrice));
    }

    [Fact]
    public void Removed_line_numbers_are_not_reused()
    {
        var requisition = Draft(lines: [Line(), Line(), Line()]);

        requisition.RemoveLine(2);
        var added = requisition.AddLine(Line());

        Assert.Equal([1, 3, 4], requisition.Lines.Select(l => l.LineNumber));
        Assert.Equal(4, added.LineNumber);
        Assert.Equal(3_000m, requisition.Total);
    }

    [Fact]
    public void Changing_a_line_updates_the_total()
    {
        var requisition = Draft(lines: [Line(), Line()]);

        requisition.UpdateLine(2, Line(Travel, 4m, 25m, "Taxi"));

        Assert.Equal((Travel, "Taxi", 100m), (requisition.Lines[1].CategoryId, requisition.Lines[1].Description, requisition.Lines[1].Amount));
        Assert.Equal(1_100m, requisition.Total);
    }

    [Fact]
    public void Unknown_line_is_not_found()
    {
        var requisition = Draft(lines: [Line()]);

        Assert.Equal("Requisition line 9 was not found.", Assert.Throws<NotFoundException>(() => requisition.RemoveLine(9)).Message);
        Assert.Throws<NotFoundException>(() => requisition.UpdateLine(9, Line()));
    }

    [Theory]
    [InlineData(0, 10, "Quantity must be greater than zero.")]
    [InlineData(1000000.01, 10, "Quantity must be at most 1000000.00.")]
    [InlineData(1.234, 10, "Quantity can have at most 2 decimals.")]
    [InlineData(1, 0, "Unit price must be greater than zero.")]
    [InlineData(1, 100000000.01, "Unit price must be at most 100000000.00.")]
    [InlineData(0.01, 0.01, "The line amount rounds to zero; increase the quantity or the unit price.")]
    public void Line_values_are_checked(decimal quantity, decimal unitPrice, string message)
    {
        var requisition = Draft();

        Assert.Equal(message, Assert.Throws<BusinessRuleException>(() => requisition.AddLine(Line(quantity: quantity, unitPrice: unitPrice))).Message);
        Assert.Empty(requisition.Lines);
    }

    [Fact]
    public void Requisition_holds_at_most_a_hundred_lines()
    {
        var requisition = Draft(lines: Enumerable.Range(0, Requisition.MaxLines).Select(_ => Line()).ToArray());

        Assert.Equal("too_many_lines", Assert.Throws<BusinessRuleException>(() => requisition.AddLine(Line())).Code);
    }

    [Fact]
    public void Demands_add_up_the_lines_per_category()
    {
        var requisition = Draft(lines: [Line(Travel, 1m, 200m), Line(Equipment, 2m, 300m), Line(Travel, 1m, 50m)]);

        Assert.Equal([new BudgetDemand(Equipment, 600m), new BudgetDemand(Travel, 250m)], requisition.Demands);
        Assert.Equal([Equipment, Travel], requisition.CategoryIds);
    }

    [Fact]
    public void Details_can_be_changed_while_draft()
    {
        var requisition = Draft();

        requisition.UpdateDetails("Desks", "Two new starters", new DateOnly(2026, 5, 1));

        Assert.Equal(("Desks", "Two new starters", (DateOnly?)new DateOnly(2026, 5, 1)), (requisition.Title, requisition.Justification, requisition.NeededBy));
    }

    [Fact]
    public void Submitted_requisition_cannot_be_changed()
    {
        var requisition = Submitted([Budget(1)]);

        var exception = Assert.Throws<BusinessRuleException>(() => requisition.AddLine(Line()));

        Assert.Equal(("requisition_not_draft", "Requisition 100 is Submitted; only drafts can be changed."), (exception.Code, exception.Message));
        Assert.Throws<BusinessRuleException>(() => requisition.UpdateDetails("Other", null, null));
        Assert.Throws<BusinessRuleException>(() => requisition.RemoveLine(1));
        Assert.Throws<BusinessRuleException>(() => requisition.UpdateLine(1, Line()));
    }
}

public class RequisitionSubmissionTests
{
    [Fact]
    public void Submitting_reserves_the_money_in_each_category_budget()
    {
        var equipment = Budget(1, Equipment, 10_000m);
        var travel = Budget(2, Travel, 2_000m);
        var requisition = Draft(lines: [Line(Equipment, 2m, 1_500m), Line(Travel, 1m, 400m), Line(Equipment, 1m, 500m)]);

        requisition.Submit([travel, equipment], Year, "requester1", Now);

        Assert.Equal((RequisitionStatus.Submitted, "requester1", (DateTimeOffset?)Now), (requisition.Status, requisition.SubmittedBy, requisition.SubmittedAt));
        Assert.Equal([new BudgetReservation(1, Equipment, 3_500m), new BudgetReservation(2, Travel, 400m)], requisition.Reservations);
        Assert.Equal((3_500m, 400m), (equipment.Reserved, travel.Reserved));
        Assert.Equal(100, equipment.Movements[^1].RequisitionId);
    }

    [Fact]
    public void Submission_that_one_budget_cannot_cover_reserves_nothing()
    {
        var equipment = Budget(1, Equipment, 10_000m);
        var travel = Budget(2, Travel, 300m);
        var requisition = Draft(lines: [Line(Equipment, 1m, 1_000m), Line(Travel, 1m, 400m)]);

        var exception = Assert.Throws<BusinessRuleException>(() => requisition.Submit([equipment, travel], Year, "requester1", Now));

        Assert.Equal("budget_check_failed", exception.Code);
        Assert.Equal("The budget check failed: category 11 needs 400.00 but only 300.00 is available.", exception.Message);
        Assert.Equal((0m, 0m, RequisitionStatus.Draft), (equipment.Reserved, travel.Reserved, requisition.Status));
        Assert.Empty(requisition.Reservations);
    }

    [Fact]
    public void Category_without_a_budget_fails_the_submission()
    {
        var requisition = Draft(lines: [Line(Supplies)]);

        var exception = Assert.Throws<BusinessRuleException>(() => requisition.Submit([Budget(1)], Year, "requester1", Now));

        Assert.Equal("The budget check failed: category 12 has no budget.", exception.Message);
    }

    [Fact]
    public void Budgets_of_other_departments_and_years_are_not_used()
    {
        var requisition = Draft(lines: [Line()]);
        Budget[] budgets = [Budget(1, department: Marketing), Budget(2, year: Year + 1)];

        Assert.Equal("budget_check_failed", Assert.Throws<BusinessRuleException>(() => requisition.Submit(budgets, Year, "requester1", Now)).Code);
        Assert.All(budgets, b => Assert.Equal(0m, b.Reserved));
    }

    [Fact]
    public void Budget_check_compares_without_reserving()
    {
        var budget = Budget(1, amount: 800m);
        var requisition = Draft(lines: [Line(quantity: 1m, unitPrice: 1_000m)]);

        var check = requisition.CheckBudget([budget]);

        Assert.Equal((false, 200m), (check.Passes, check.TotalShortfall));
        Assert.Equal(0m, budget.Reserved);
    }

    [Fact]
    public void Empty_requisition_cannot_be_submitted()
    {
        var exception = Assert.Throws<BusinessRuleException>(() => Draft().Submit([Budget(1)], Year, "requester1", Now));

        Assert.Equal(("empty_requisition", "Requisition 100 has no lines."), (exception.Code, exception.Message));
    }

    [Fact]
    public void Requisition_for_an_ended_year_cannot_be_submitted()
    {
        var requisition = Draft(year: Year - 1, lines: [Line()]);

        var exception = Assert.Throws<BusinessRuleException>(() => requisition.Submit([Budget(1, year: Year - 1)], Year, "requester1", Now));

        Assert.Equal("financial_year_ended", exception.Code);
    }

    [Fact]
    public void Requisition_for_next_year_uses_next_year_budgets()
    {
        var next = Budget(2, year: Year + 1);
        var requisition = Draft(year: Year + 1, lines: [Line()]);

        requisition.Submit([Budget(1), next], Year, "requester1", Now);

        Assert.Equal(1_000m, next.Reserved);
    }

    [Fact]
    public void Requisition_cannot_be_submitted_twice()
    {
        var budget = Budget(1);
        var requisition = Submitted([budget]);

        Assert.Throws<InvalidStatusTransitionException>(() => requisition.Submit([budget], Year, "requester1", Now));
        Assert.Equal(1_000m, budget.Reserved);
    }

    [Fact]
    public void Second_requisition_sees_what_the_first_reserved()
    {
        var budget = Budget(1, amount: 1_500m);
        Submitted([budget], Line(unitPrice: 1_000m));
        var second = Draft(id: 101, lines: [Line(unitPrice: 1_000m)]);

        Assert.Throws<BusinessRuleException>(() => second.Submit([budget], Year, "requester2", Now));
        Assert.Equal(1_000m, budget.Reserved);
    }
}

public class RequisitionDecisionTests
{
    [Fact]
    public void Approval_records_the_approver_and_raises_an_event()
    {
        var requisition = Submitted([Budget(1)], Line(quantity: 2m, unitPrice: 750m));

        requisition.Approve("approver1", " Agreed ", Now);

        Assert.Equal((RequisitionStatus.Approved, "approver1", "Agreed"), (requisition.Status, requisition.ApprovedBy, requisition.ApprovalComment));
        var approved = Assert.IsType<RequisitionApproved>(Assert.Single(requisition.DequeueDomainEvents()));
        Assert.Equal(new RequisitionApproved(100, Operations, Year, 1_500m, "requester1", "approver1", Now), approved);
    }

    [Theory]
    [InlineData("requester1")]
    [InlineData("REQUESTER1")]
    public void Submitter_cannot_approve(string approver)
    {
        var requisition = Submitted([Budget(1)]);

        var exception = Assert.Throws<BusinessRuleException>(() => requisition.Approve(approver, null, Now));

        Assert.Equal(("self_approval", "Requisition 100 was submitted by requester1 and must be approved by someone else."), (exception.Code, exception.Message));
        Assert.False(requisition.HasDomainEvents);
    }

    [Fact]
    public void Draft_cannot_be_approved()
    {
        Assert.Throws<InvalidStatusTransitionException>(() => Draft(lines: [Line()]).Approve("approver1", null, Now));
    }

    [Fact]
    public void Rejection_releases_the_money()
    {
        var budget = Budget(1);
        var requisition = Submitted([budget]);

        requisition.Reject("approver1", "Not needed", [budget], Now);

        Assert.Equal((RequisitionStatus.Rejected, "approver1", "Not needed"), (requisition.Status, requisition.RejectedBy, requisition.RejectionReason));
        Assert.Equal(0m, budget.Reserved);
        Assert.Equal("Released: requisition 100 rejected", budget.Movements[^1].Description);
    }

    [Fact]
    public void Rejection_needs_a_reason()
    {
        var budget = Budget(1);
        var requisition = Submitted([budget]);

        Assert.Equal("Reason is required.", Assert.Throws<BusinessRuleException>(() => requisition.Reject("approver1", "", [budget], Now)).Message);
        Assert.Equal(1_000m, budget.Reserved);
    }

    [Fact]
    public void Approved_requisition_cannot_be_rejected()
    {
        var budget = Budget(1);

        Assert.Throws<InvalidStatusTransitionException>(() => Approved([budget]).Reject("approver2", "Late", [budget], Now));
    }

    [Fact]
    public void Draft_can_be_cancelled_without_touching_budgets()
    {
        var requisition = Draft(lines: [Line()]);

        requisition.Cancel("requester1", "Duplicate", [], Now);

        Assert.Equal((RequisitionStatus.Cancelled, "Duplicate"), (requisition.Status, requisition.CancellationReason));
    }

    [Fact]
    public void Cancelling_a_submitted_or_approved_requisition_releases_its_money()
    {
        var first = Budget(1, Equipment);
        var second = Budget(2, Travel);
        var submitted = Submitted([first, second], Line(Equipment), Line(Travel, unitPrice: 200m));
        var approvedBudget = Budget(3, Supplies);
        var approved = Approved([approvedBudget], Line(Supplies));

        submitted.Cancel("requester1", "No longer needed", [first, second], Now);
        approved.Cancel("requester1", "No longer needed", [approvedBudget], Now);

        Assert.Equal((0m, 0m, 0m), (first.Reserved, second.Reserved, approvedBudget.Reserved));
        Assert.Equal("Released: requisition 100 cancelled", approvedBudget.Movements[^1].Description);
    }

    [Fact]
    public void Releasing_needs_the_budget_that_holds_the_money()
    {
        var requisition = Submitted([Budget(1)]);

        Assert.Throws<InvalidOperationException>(() => requisition.Cancel("requester1", "Gone", [Budget(2)], Now));
    }

    [Fact]
    public void Order_turns_the_reservation_into_spend()
    {
        var budget = Budget(1);
        var requisition = Approved([budget], Line(quantity: 3m, unitPrice: 500m));

        requisition.ConvertToOrder("buyer1", [budget], Now);

        Assert.Equal((RequisitionStatus.Ordered, "PO-2025-00100", "buyer1"), (requisition.Status, requisition.OrderNumber, requisition.OrderedBy));
        Assert.Equal(new BudgetFigures(10_000m, 0m, 1_500m), budget.Figures);
        Assert.Empty(requisition.AllowedTransitions);
    }

    [Fact]
    public void Only_approved_requisitions_become_orders()
    {
        var budget = Budget(1);

        Assert.Throws<InvalidStatusTransitionException>(() => Submitted([budget]).ConvertToOrder("buyer1", [budget], Now));
        Assert.Equal(1_000m, budget.Reserved);
    }

    [Fact]
    public void Ordered_requisition_cannot_be_cancelled()
    {
        var budget = Budget(1);
        var requisition = Approved([budget]);
        requisition.ConvertToOrder("buyer1", [budget], Now);

        Assert.Throws<InvalidStatusTransitionException>(() => requisition.Cancel("requester1", "Too late", [budget], Now));
    }

    [Theory]
    [InlineData(2025, 7, "PO-2025-00007")]
    [InlineData(2026, 123456, "PO-2026-123456")]
    public void Order_numbers_carry_the_year_and_requisition(int year, int id, string number)
    {
        Assert.Equal(number, Requisition.OrderNumberFor(year, id));
    }

    [Theory]
    [InlineData(RequisitionStatus.Draft, RequisitionStatus.Submitted, true)]
    [InlineData(RequisitionStatus.Draft, RequisitionStatus.Cancelled, true)]
    [InlineData(RequisitionStatus.Draft, RequisitionStatus.Approved, false)]
    [InlineData(RequisitionStatus.Submitted, RequisitionStatus.Approved, true)]
    [InlineData(RequisitionStatus.Submitted, RequisitionStatus.Rejected, true)]
    [InlineData(RequisitionStatus.Submitted, RequisitionStatus.Ordered, false)]
    [InlineData(RequisitionStatus.Approved, RequisitionStatus.Ordered, true)]
    [InlineData(RequisitionStatus.Approved, RequisitionStatus.Rejected, false)]
    [InlineData(RequisitionStatus.Rejected, RequisitionStatus.Submitted, false)]
    [InlineData(RequisitionStatus.Cancelled, RequisitionStatus.Draft, false)]
    public void Transitions_follow_the_table(RequisitionStatus from, RequisitionStatus to, bool allowed)
    {
        Assert.Equal(allowed, Requisition.Transitions.CanTransition(from, to));
    }

    [Fact]
    public void Ordered_rejected_and_cancelled_are_final()
    {
        Assert.All(
            [RequisitionStatus.Ordered, RequisitionStatus.Rejected, RequisitionStatus.Cancelled],
            status => Assert.True(Requisition.Transitions.IsFinal(status)));
    }
}
