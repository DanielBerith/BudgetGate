using BudgetGate.Application.Budgets;
using BudgetGate.Application.Common;
using BudgetGate.Application.Reference;
using BudgetGate.Application.Requisitions;
using BudgetGate.Domain.Budgets;
using BudgetGate.Domain.Requisitions;

namespace BudgetGate.UnitTests.Application;

public class RequestValidatorTests
{
    private const int CurrentYear = TestData.Year;
    private static readonly DateOnly Today = TestData.Today;

    private static string[] Errors(ValidationResult result, string field) =>
        result.Errors.TryGetValue(field, out var messages) ? messages : [];

    private static RequisitionLineRequest Line(int? category = 1, string? description = "Laptop", decimal? quantity = 1m, decimal? unitPrice = 100m) =>
        new(category, description, quantity, unitPrice);

    private static CreateRequisitionRequest Requisition(int? year = null, DateOnly? neededBy = null, params RequisitionLineRequest[] lines) =>
        new(1, year, "Laptops", null, neededBy, lines);

    [Fact]
    public void Reference_item_needs_a_code_of_letters_digits_and_dashes()
    {
        var result = ReferenceItemValidator.Validate(new CreateReferenceItemRequest("OPS 1", ""));

        Assert.Equal(["Can only contain letters, digits and dashes."], Errors(result, "code"));
        Assert.Equal(["Required."], Errors(result, "name"));
        Assert.True(ReferenceItemValidator.Validate(new CreateReferenceItemRequest("OPS-1", "Operations")).IsValid);
    }

    [Fact]
    public void Reference_rename_and_query_are_checked()
    {
        Assert.Equal(["Must be at most 100 characters."], Errors(ReferenceItemValidator.Validate(new RenameReferenceItemRequest(new string('n', 101))), "name"));
        Assert.NotEmpty(Errors(ReferenceItemValidator.Validate(new ReferenceItemQuery(new string('s', 101))), "search"));
        Assert.NotEmpty(Errors(ReferenceItemValidator.Validate(new ReferenceItemQuery(Page: 0)), "page"));
    }

    [Fact]
    public void Budget_needs_department_category_year_and_amount()
    {
        var result = BudgetValidator.Validate(new CreateBudgetRequest(null, 0, null, null, null), CurrentYear);

        Assert.Equal(["Required."], Errors(result, "departmentId"));
        Assert.Equal(["Must be a positive number."], Errors(result, "categoryId"));
        Assert.Equal(["Required."], Errors(result, "financialYear"));
        Assert.Equal(["Required."], Errors(result, "amount"));
    }

    [Theory]
    [InlineData(2024)]
    [InlineData(2027)]
    public void Budget_can_be_set_for_this_year_and_the_next(int year)
    {
        var result = BudgetValidator.Validate(new CreateBudgetRequest(1, 1, year, 100m, null), CurrentYear);

        Assert.Equal(["Must be between 2025 and 2026."], Errors(result, "financialYear"));
    }

    [Theory]
    [InlineData(-0.01, "Must be at least 0.")]
    [InlineData(1000000000.01, "Must be at most 1000000000.")]
    [InlineData(1.005, "Can have at most 2 decimals.")]
    public void Budget_amount_is_checked(decimal amount, string message)
    {
        Assert.Equal([message], Errors(BudgetValidator.Validate(new ReviseBudgetRequest(amount, null)), "amount"));
    }

    [Fact]
    public void Budget_threshold_is_a_percentage()
    {
        Assert.Equal(["Must be between 1 and 100."], Errors(BudgetValidator.Validate(new CreateBudgetRequest(1, 1, 2025, 0m, 101), CurrentYear), "warningThresholdPercent"));
        Assert.True(BudgetValidator.Validate(new ReviseBudgetRequest(0m, 1)).IsValid);
    }

    [Fact]
    public void Budget_queries_are_checked()
    {
        Assert.NotEmpty(Errors(BudgetValidator.Validate(new BudgetQuery(FinancialYear: 1999)), "financialYear"));
        Assert.NotEmpty(Errors(BudgetValidator.Validate(new BudgetQuery(DepartmentId: -1)), "departmentId"));
        Assert.Equal(
            ["Must be one of: Allocated, Revised, Reserved, Released, Spent."],
            Errors(BudgetValidator.Validate(new BudgetMovementQuery((BudgetMovementKind)9)), "kind"));
        Assert.NotEmpty(Errors(BudgetValidator.Validate(new BudgetStatusQuery(2101)), "financialYear"));
        Assert.True(BudgetValidator.Validate(new BudgetStatusQuery()).IsValid);
    }

    [Fact]
    public void Valid_requisition_passes()
    {
        Assert.True(RequisitionValidator.Validate(Requisition(2026, Today, Line()), CurrentYear, Today).IsValid);
        Assert.True(RequisitionValidator.Validate(Requisition(), CurrentYear, Today).IsValid);
    }

    [Fact]
    public void Requisition_needs_a_department_and_title()
    {
        var result = RequisitionValidator.Validate(new CreateRequisitionRequest(null, null, " ", new string('j', 1001), null, null), CurrentYear, Today);

        Assert.Equal(["Required."], Errors(result, "departmentId"));
        Assert.Equal(["Required."], Errors(result, "title"));
        Assert.Equal(["Must be at most 1000 characters."], Errors(result, "justification"));
    }

    [Fact]
    public void Requisition_year_is_this_one_or_the_next()
    {
        Assert.Equal(["Must be between 2025 and 2026."], Errors(RequisitionValidator.Validate(Requisition(2024), CurrentYear, Today), "financialYear"));
    }

    [Fact]
    public void Needed_by_date_cannot_be_in_the_past()
    {
        var result = RequisitionValidator.Validate(Requisition(neededBy: Today.AddDays(-1)), CurrentYear, Today);

        Assert.Equal(["Must be on or after 2026-03-16."], Errors(result, "neededBy"));
        Assert.Equal(
            ["Must be on or after 2026-03-16."],
            Errors(RequisitionValidator.Validate(new UpdateRequisitionRequest("Laptops", null, Today.AddDays(-1)), Today), "neededBy"));
    }

    [Fact]
    public void Line_errors_name_the_line()
    {
        var result = RequisitionValidator.Validate(Requisition(null, null, Line(), Line(null, "", 0m, 1.001m)), CurrentYear, Today);

        Assert.Equal(["Required."], Errors(result, "lines[1].categoryId"));
        Assert.Equal(["Required."], Errors(result, "lines[1].description"));
        Assert.Equal(["Must be greater than 0."], Errors(result, "lines[1].quantity"));
        Assert.Equal(["Can have at most 2 decimals."], Errors(result, "lines[1].unitPrice"));
        Assert.Empty(Errors(result, "lines[0].quantity"));
    }

    [Fact]
    public void Requisition_cannot_start_with_more_than_a_hundred_lines()
    {
        var lines = Enumerable.Range(0, 101).Select(_ => Line()).ToArray();

        Assert.Equal(["Can have at most 100 lines."], Errors(RequisitionValidator.Validate(Requisition(null, null, lines), CurrentYear, Today), "lines"));
    }

    [Fact]
    public void Single_line_request_is_checked_without_a_prefix()
    {
        var result = RequisitionValidator.Validate(Line(quantity: 1_000_001m, unitPrice: null));

        Assert.Equal(["Must be at most 1000000."], Errors(result, "quantity"));
        Assert.Equal(["Required."], Errors(result, "unitPrice"));
    }

    [Fact]
    public void Decisions_check_their_text()
    {
        Assert.NotEmpty(Errors(RequisitionValidator.Validate(new ApproveRequisitionRequest(new string('c', 501))), "comment"));
        Assert.True(RequisitionValidator.Validate(new ApproveRequisitionRequest(null)).IsValid);
        Assert.Equal(["Required."], Errors(RequisitionValidator.Validate(new ReasonRequest(null)), "reason"));
    }

    [Fact]
    public void Requisition_query_is_checked()
    {
        var result = RequisitionValidator.Validate(new RequisitionQuery(
            DepartmentId: 0,
            Status: (RequisitionStatus)42,
            FinancialYear: 1999,
            CreatedFrom: Today,
            CreatedTo: Today.AddDays(-1),
            MinTotal: 500m,
            MaxTotal: 100m,
            PageSize: 101));

        Assert.NotEmpty(Errors(result, "departmentId"));
        Assert.Equal(["Must be one of: Draft, Submitted, Approved, Ordered, Rejected, Cancelled."], Errors(result, "status"));
        Assert.NotEmpty(Errors(result, "financialYear"));
        Assert.Equal(["Must be on or after createdFrom."], Errors(result, "createdTo"));
        Assert.Equal(["Must be at least minTotal."], Errors(result, "maxTotal"));
        Assert.NotEmpty(Errors(result, "pageSize"));
    }

    [Fact]
    public void Negative_total_filter_is_refused()
    {
        Assert.Equal(["Must be at least 0."], Errors(RequisitionValidator.Validate(new RequisitionQuery(MinTotal: -1m)), "minTotal"));
    }
}
