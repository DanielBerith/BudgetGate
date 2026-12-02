using BudgetGate.Application.Abstractions;
using BudgetGate.Domain.Budgets;
using BudgetGate.Infrastructure.Events;
using BudgetGate.Infrastructure.Persistence;
using BudgetGate.Infrastructure.Seeding;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Options;

namespace BudgetGate.Infrastructure;

public sealed class FinancialYearOptions
{
    public const string SectionName = "FinancialYear";

    /// <summary>The month in which the financial year starts, 1 to 12.</summary>
    public int StartMonth { get; set; } = 4;
}

public static class DependencyInjection
{
    public const string ConnectionStringName = "BudgetGate";

    public static IServiceCollection AddInfrastructure(this IServiceCollection services, IConfiguration configuration)
    {
        var connectionString = configuration.GetConnectionString(ConnectionStringName)
            ?? throw new InvalidOperationException($"Connection string '{ConnectionStringName}' is not configured.");

        services.Configure<DatabaseOptions>(configuration.GetSection(DatabaseOptions.SectionName));
        services.Configure<FinancialYearOptions>(configuration.GetSection(FinancialYearOptions.SectionName));
        services.AddSingleton(provider => new FinancialYearCalendar(provider.GetRequiredService<IOptions<FinancialYearOptions>>().Value.StartMonth));
        services.AddDbContext<AppDbContext>(options => options.UseSqlite(connectionString));
        services.AddScoped<IAppDbContext>(provider => provider.GetRequiredService<AppDbContext>());
        services.AddScoped<IDomainEventDispatcher, DomainEventDispatcher>();
        services.TryAddScoped<ICurrentUser, SystemUser>();
        services.TryAddSingleton(TimeProvider.System);
        services.AddScoped<DataSeeder>();
        return services;
    }
}
