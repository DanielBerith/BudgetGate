using BudgetGate.Application.Reference;

namespace BudgetGate.Api.Endpoints;

public static class ReferenceEndpoints
{
    public static IEndpointRouteBuilder MapReferenceEndpoints(this IEndpointRouteBuilder app)
    {
        Map(app, "/api/departments", "Departments", typeof(DepartmentService));
        Map(app, "/api/categories", "Categories", typeof(CategoryService));
        return app;
    }

    /// <summary>Departments and categories share the same endpoints; <paramref name="serviceType"/> picks the service.</summary>
    private static void Map(IEndpointRouteBuilder app, string path, string tag, Type serviceType)
    {
        var group = app.MapGroup(path).WithTags(tag);
        IReferenceItemService Service(HttpContext http) => (IReferenceItemService)http.RequestServices.GetRequiredService(serviceType);

        group.MapGet("/", ([AsParameters] ReferenceItemQuery query, HttpContext http, CancellationToken ct) =>
            Service(http).ListAsync(query, ct));

        group.MapGet("/{id:int}", (int id, HttpContext http, CancellationToken ct) =>
            Service(http).GetAsync(id, ct));

        group.MapPost("/", async (CreateReferenceItemRequest request, HttpContext http, CancellationToken ct) =>
        {
            var item = await Service(http).CreateAsync(request, ct);
            return TypedResults.Created($"{path}/{item.Id}", item);
        });

        group.MapPut("/{id:int}", (int id, RenameReferenceItemRequest request, HttpContext http, CancellationToken ct) =>
            Service(http).RenameAsync(id, request, ct));

        group.MapPost("/{id:int}/deactivate", (int id, HttpContext http, CancellationToken ct) =>
            Service(http).DeactivateAsync(id, ct));

        group.MapPost("/{id:int}/activate", (int id, HttpContext http, CancellationToken ct) =>
            Service(http).ActivateAsync(id, ct));
    }
}
