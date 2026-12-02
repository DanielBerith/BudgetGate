using System.Net;
using BudgetGate.Application.Budgets;
using BudgetGate.Application.Reference;
using BudgetGate.Application.Requisitions;

namespace BudgetGate.IntegrationTests.Infrastructure;

/// <summary>Shortcuts for setting up departments, budgets and requisitions through the HTTP API.</summary>
public sealed class TestApi(ApiFactory factory, string actor)
{
    /// <summary>The financial year of the test clock: 1 April 2025 to 31 March 2026.</summary>
    public const int Year = 2025;

    public static readonly DateOnly Today = new(2026, 3, 16);

    public HttpClient Client { get; } = factory.ClientFor(actor);

    /// <summary>The same API used by someone else, for decisions that the requester cannot make.</summary>
    public TestApi As(string otherActor) => new(factory, otherActor);

    public static string UniqueCode(string prefix) => $"{prefix}{Guid.NewGuid().ToString("N")[..8].ToUpperInvariant()}";

    public async Task<ReferenceItemDto> CreateDepartmentAsync() =>
        await (await Client.PostJsonAsync("/api/departments", new CreateReferenceItemRequest(UniqueCode("D"), "Department"))).ReadAsync<ReferenceItemDto>(HttpStatusCode.Created);

    public async Task<ReferenceItemDto> CreateCategoryAsync() =>
        await (await Client.PostJsonAsync("/api/categories", new CreateReferenceItemRequest(UniqueCode("C"), "Category"))).ReadAsync<ReferenceItemDto>(HttpStatusCode.Created);

    public Task<HttpResponseMessage> PostBudgetAsync(int departmentId, int categoryId, decimal amount, int year = Year, int? threshold = null) =>
        Client.PostJsonAsync("/api/budgets", new CreateBudgetRequest(departmentId, categoryId, year, amount, threshold));

    public async Task<BudgetDto> CreateBudgetAsync(int departmentId, int categoryId, decimal amount, int year = Year, int? threshold = null) =>
        await (await PostBudgetAsync(departmentId, categoryId, amount, year, threshold)).ReadAsync<BudgetDto>(HttpStatusCode.Created);

    /// <summary>A new department and category with one budget of <paramref name="amount"/> for the current year.</summary>
    public async Task<BudgetDto> NewBudgetAsync(decimal amount = 10_000m, int? threshold = null)
    {
        var department = await CreateDepartmentAsync();
        var category = await CreateCategoryAsync();
        return await CreateBudgetAsync(department.Id, category.Id, amount, threshold: threshold);
    }

    public Task<BudgetDto> GetBudgetAsync(int id) => Client.GetOkAsync<BudgetDto>($"/api/budgets/{id}");

    public static RequisitionLineRequest Line(int categoryId, decimal quantity = 1m, decimal unitPrice = 1_000m, string description = "Item") =>
        new(categoryId, description, quantity, unitPrice);

    public Task<HttpResponseMessage> PostRequisitionAsync(int departmentId, int? year = null, params RequisitionLineRequest[] lines) =>
        Client.PostJsonAsync("/api/requisitions", new CreateRequisitionRequest(departmentId, year, "Sample requisition", null, null, lines));

    public async Task<RequisitionDto> DraftAsync(int departmentId, params RequisitionLineRequest[] lines) =>
        await (await PostRequisitionAsync(departmentId, null, lines)).ReadAsync<RequisitionDto>(HttpStatusCode.Created);

    /// <summary>A draft for <paramref name="amount"/> charged to <paramref name="budget"/>.</summary>
    public Task<RequisitionDto> DraftAgainstAsync(BudgetDto budget, decimal amount) =>
        DraftAsync(budget.DepartmentId, Line(budget.CategoryId, 1m, amount));

    public Task<HttpResponseMessage> PostAsync(int requisitionId, string action, object? body = null) =>
        body is null
            ? Client.PostAsync($"/api/requisitions/{requisitionId}/{action}", null)
            : Client.PostJsonAsync($"/api/requisitions/{requisitionId}/{action}", body);

    public async Task<RequisitionDto> SubmitAsync(int requisitionId) =>
        await (await PostAsync(requisitionId, "submit")).ReadAsync<RequisitionDto>();

    public async Task<RequisitionDto> SubmittedAsync(BudgetDto budget, decimal amount) =>
        await SubmitAsync((await DraftAgainstAsync(budget, amount)).Id);

    /// <summary>Submitted by this actor and approved by approver1.</summary>
    public async Task<RequisitionDto> ApprovedAsync(BudgetDto budget, decimal amount)
    {
        var submitted = await SubmittedAsync(budget, amount);
        return await (await As("approver1").PostAsync(submitted.Id, "approve")).ReadAsync<RequisitionDto>();
    }

    public async Task<RequisitionDto> OrderedAsync(BudgetDto budget, decimal amount)
    {
        var approved = await ApprovedAsync(budget, amount);
        return await (await As("buyer1").PostAsync(approved.Id, "order")).ReadAsync<RequisitionDto>();
    }

    public Task<RequisitionDto> GetRequisitionAsync(int id) => Client.GetOkAsync<RequisitionDto>($"/api/requisitions/{id}");
}
