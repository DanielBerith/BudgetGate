using System.Net;
using BudgetGate.Application.Common;
using BudgetGate.Application.Reference;
using BudgetGate.IntegrationTests.Infrastructure;

namespace BudgetGate.IntegrationTests;

public class ReferenceApiTests(ApiFactory factory) : IClassFixture<ApiFactory>
{
    private readonly TestApi _api = factory.Api();

    [Theory]
    [InlineData("/api/departments")]
    [InlineData("/api/categories")]
    public async Task Created_item_is_active_with_an_upper_case_code(string path)
    {
        var code = TestApi.UniqueCode("X");

        var response = await _api.Client.PostJsonAsync(path, new CreateReferenceItemRequest(code.ToLowerInvariant(), " Sample "));

        var item = await response.ReadAsync<ReferenceItemDto>(HttpStatusCode.Created);
        Assert.Equal($"{path}/{item.Id}", response.Headers.Location?.OriginalString);
        Assert.Equal((code, "Sample", true), (item.Code, item.Name, item.IsActive));
        Assert.Equal(item, await _api.Client.GetOkAsync<ReferenceItemDto>($"{path}/{item.Id}"));
    }

    [Fact]
    public async Task Codes_are_unique_per_kind()
    {
        var department = await _api.CreateDepartmentAsync();

        var duplicate = await _api.Client.PostJsonAsync("/api/departments", new CreateReferenceItemRequest(department.Code.ToLowerInvariant(), "Other"));
        var sameCodeAsCategory = await _api.Client.PostJsonAsync("/api/categories", new CreateReferenceItemRequest(department.Code, "Other"));

        Assert.Contains(department.Code, (await duplicate.ProblemAsync(HttpStatusCode.Conflict)).GetProperty("detail").GetString(), StringComparison.Ordinal);
        await sameCodeAsCategory.ShouldHaveStatusAsync(HttpStatusCode.Created);
    }

    [Fact]
    public async Task Invalid_item_is_a_validation_error()
    {
        var problem = await (await _api.Client.PostJsonAsync("/api/categories", new CreateReferenceItemRequest("A B", null))).ProblemAsync(HttpStatusCode.BadRequest);

        Assert.Equal(["Can only contain letters, digits and dashes."], problem.FieldErrors("code"));
        Assert.Equal(["Required."], problem.FieldErrors("name"));
    }

    [Fact]
    public async Task Rename_keeps_the_code()
    {
        var category = await _api.CreateCategoryAsync();

        var renamed = await (await _api.Client.PutJsonAsync($"/api/categories/{category.Id}", new RenameReferenceItemRequest("Renamed"))).ReadAsync<ReferenceItemDto>();

        Assert.Equal((category.Code, "Renamed"), (renamed.Code, renamed.Name));
    }

    [Fact]
    public async Task List_searches_filters_and_pages()
    {
        var first = await _api.CreateCategoryAsync();
        var second = await _api.CreateCategoryAsync();
        await _api.Client.PostAsync($"/api/categories/{second.Id}/deactivate", null);

        var found = await _api.Client.GetOkAsync<PagedResult<ReferenceItemDto>>($"/api/categories?search={first.Code.ToLowerInvariant()}");
        var inactive = await _api.Client.GetOkAsync<PagedResult<ReferenceItemDto>>("/api/categories?isActive=false&pageSize=100");
        var page = await _api.Client.GetOkAsync<PagedResult<ReferenceItemDto>>("/api/categories?pageSize=1&page=2");

        Assert.Equal(first.Id, Assert.Single(found.Items).Id);
        Assert.Contains(inactive.Items, c => c.Id == second.Id);
        Assert.DoesNotContain(inactive.Items, c => c.Id == first.Id);
        Assert.Single(page.Items);
    }

    [Fact]
    public async Task Department_holding_budget_cannot_be_deactivated()
    {
        var budget = await _api.NewBudgetAsync();
        await _api.SubmittedAsync(budget, 100m);

        var problem = await (await _api.Client.PostAsync($"/api/departments/{budget.DepartmentId}/deactivate", null)).ProblemAsync(HttpStatusCode.UnprocessableEntity);

        Assert.Equal("department_has_open_requisitions", problem.Code());
    }

    [Fact]
    public async Task Drafts_of_an_inactive_department_cannot_be_submitted()
    {
        var budget = await _api.NewBudgetAsync();
        var draft = await _api.DraftAgainstAsync(budget, 100m);

        await (await _api.Client.PostAsync($"/api/departments/{budget.DepartmentId}/deactivate", null)).ShouldHaveStatusAsync(HttpStatusCode.OK);
        var problem = await (await _api.PostAsync(draft.Id, "submit")).ProblemAsync(HttpStatusCode.UnprocessableEntity);
        var newDraft = await (await _api.PostRequisitionAsync(budget.DepartmentId)).ProblemAsync(HttpStatusCode.UnprocessableEntity);

        Assert.Equal("department_inactive", problem.Code());
        Assert.Equal("department_inactive", newDraft.Code());
    }

    [Fact]
    public async Task Inactive_category_blocks_new_lines_and_submissions_but_can_be_reactivated()
    {
        var budget = await _api.NewBudgetAsync();
        var draft = await _api.DraftAgainstAsync(budget, 100m);
        await _api.Client.PostAsync($"/api/categories/{budget.CategoryId}/deactivate", null);

        var submit = await (await _api.PostAsync(draft.Id, "submit")).ProblemAsync(HttpStatusCode.UnprocessableEntity);
        var addLine = await (await _api.Client.PostJsonAsync($"/api/requisitions/{draft.Id}/lines", TestApi.Line(budget.CategoryId))).ProblemAsync(HttpStatusCode.UnprocessableEntity);
        await (await _api.Client.PostAsync($"/api/categories/{budget.CategoryId}/activate", null)).ShouldHaveStatusAsync(HttpStatusCode.OK);

        Assert.Equal(("category_inactive", "category_inactive"), (submit.Code(), addLine.Code()));
        Assert.Equal(Domain.Requisitions.RequisitionStatus.Submitted, (await _api.SubmitAsync(draft.Id)).Status);
    }

    [Fact]
    public async Task Switching_twice_is_refused()
    {
        var department = await _api.CreateDepartmentAsync();

        var problem = await (await _api.Client.PostAsync($"/api/departments/{department.Id}/activate", null)).ProblemAsync(HttpStatusCode.UnprocessableEntity);

        Assert.Equal("department_already_active", problem.Code());
    }

    [Theory]
    [InlineData("/api/departments/999999", "Department 999999 was not found.")]
    [InlineData("/api/categories/999999", "Category 999999 was not found.")]
    public async Task Unknown_item_is_not_found(string path, string detail)
    {
        Assert.Equal(detail, (await (await _api.Client.GetAsync(path)).ProblemAsync(HttpStatusCode.NotFound)).GetProperty("detail").GetString());
    }
}
