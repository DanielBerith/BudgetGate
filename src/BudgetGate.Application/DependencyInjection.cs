using BudgetGate.Application.Audit;
using BudgetGate.Application.Budgets;
using BudgetGate.Application.Reference;
using BudgetGate.Application.Requisitions;
using Microsoft.Extensions.DependencyInjection;

namespace BudgetGate.Application;

public static class DependencyInjection
{
    public static IServiceCollection AddApplication(this IServiceCollection services)
    {
        services.AddScoped<DepartmentService>();
        services.AddScoped<CategoryService>();
        services.AddScoped<BudgetService>();
        services.AddScoped<RequisitionService>();
        services.AddScoped<AuditService>();
        return services;
    }
}
