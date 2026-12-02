using BudgetGate.Application.Requisitions;

namespace BudgetGate.Api.Endpoints;

public static class RequisitionEndpoints
{
    public static IEndpointRouteBuilder MapRequisitionEndpoints(this IEndpointRouteBuilder app)
    {
        var group = app.MapGroup("/api/requisitions").WithTags("Requisitions");

        group.MapGet("/", ([AsParameters] RequisitionQuery query, RequisitionService service, CancellationToken ct) =>
            service.ListAsync(query, ct));

        group.MapGet("/{id:int}", (int id, RequisitionService service, CancellationToken ct) =>
            service.GetAsync(id, ct));

        group.MapPost("/", async (CreateRequisitionRequest request, RequisitionService service, CancellationToken ct) =>
        {
            var requisition = await service.CreateAsync(request, ct);
            return TypedResults.Created($"/api/requisitions/{requisition.Id}", requisition);
        });

        group.MapPut("/{id:int}", (int id, UpdateRequisitionRequest request, RequisitionService service, CancellationToken ct) =>
            service.UpdateAsync(id, request, ct));

        group.MapPost("/{id:int}/lines", (int id, RequisitionLineRequest request, RequisitionService service, CancellationToken ct) =>
            service.AddLineAsync(id, request, ct));

        group.MapPut("/{id:int}/lines/{lineNumber:int}", (int id, int lineNumber, RequisitionLineRequest request, RequisitionService service, CancellationToken ct) =>
            service.UpdateLineAsync(id, lineNumber, request, ct));

        group.MapDelete("/{id:int}/lines/{lineNumber:int}", (int id, int lineNumber, RequisitionService service, CancellationToken ct) =>
            service.RemoveLineAsync(id, lineNumber, ct));

        group.MapGet("/{id:int}/budget-check", (int id, RequisitionService service, CancellationToken ct) =>
            service.CheckBudgetAsync(id, ct));

        group.MapPost("/{id:int}/submit", (int id, RequisitionService service, CancellationToken ct) =>
            service.SubmitAsync(id, ct));

        group.MapPost("/{id:int}/approve", (int id, ApproveRequisitionRequest? request, RequisitionService service, CancellationToken ct) =>
            service.ApproveAsync(id, request ?? new ApproveRequisitionRequest(null), ct));

        group.MapPost("/{id:int}/reject", (int id, ReasonRequest request, RequisitionService service, CancellationToken ct) =>
            service.RejectAsync(id, request, ct));

        group.MapPost("/{id:int}/cancel", (int id, ReasonRequest request, RequisitionService service, CancellationToken ct) =>
            service.CancelAsync(id, request, ct));

        group.MapPost("/{id:int}/order", (int id, RequisitionService service, CancellationToken ct) =>
            service.ConvertToOrderAsync(id, ct));

        return app;
    }
}
