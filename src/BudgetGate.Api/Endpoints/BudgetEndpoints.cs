using BudgetGate.Application.Budgets;

namespace BudgetGate.Api.Endpoints;

public static class BudgetEndpoints
{
    public static IEndpointRouteBuilder MapBudgetEndpoints(this IEndpointRouteBuilder app)
    {
        var group = app.MapGroup("/api/budgets").WithTags("Budgets");

        group.MapGet("/", ([AsParameters] BudgetQuery query, BudgetService service, CancellationToken ct) =>
            service.ListAsync(query, ct));

        group.MapGet("/status", ([AsParameters] BudgetStatusQuery query, BudgetService service, CancellationToken ct) =>
            service.StatusAsync(query, ct));

        group.MapGet("/{id:int}", (int id, BudgetService service, CancellationToken ct) =>
            service.GetAsync(id, ct));

        group.MapPost("/", async (CreateBudgetRequest request, BudgetService service, CancellationToken ct) =>
        {
            var budget = await service.CreateAsync(request, ct);
            return TypedResults.Created($"/api/budgets/{budget.Id}", budget);
        });

        group.MapPut("/{id:int}", (int id, ReviseBudgetRequest request, BudgetService service, CancellationToken ct) =>
            service.ReviseAsync(id, request, ct));

        group.MapGet("/{id:int}/movements", (int id, [AsParameters] BudgetMovementQuery query, BudgetService service, CancellationToken ct) =>
            service.MovementsAsync(id, query, ct));

        return app;
    }
}
