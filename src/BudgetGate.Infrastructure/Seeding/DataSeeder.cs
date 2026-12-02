using BudgetGate.Application.Abstractions;
using BudgetGate.Application.Budgets;
using BudgetGate.Application.Common;
using BudgetGate.Application.Reference;
using BudgetGate.Application.Requisitions;
using BudgetGate.Domain.Budgets;
using BudgetGate.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace BudgetGate.Infrastructure.Seeding;

/// <summary>
/// Loads sample data into an empty database for the current financial year, so that every case is present:
/// requisitions in each status, budgets that reached their warning threshold, a draft that the budget
/// cannot cover, a draft with no budget for its category, a draft whose category was switched off, a
/// requisition for next year, and an inactive department.
/// </summary>
public sealed class DataSeeder(
    AppDbContext db,
    DepartmentService departments,
    CategoryService categories,
    BudgetService budgets,
    TimeProvider timeProvider,
    FinancialYearCalendar calendar)
{
    private readonly Dictionary<string, int> _departments = [];
    private readonly Dictionary<string, int> _categories = [];

    public async Task SeedAsync(CancellationToken cancellationToken)
    {
        if (await db.Departments.AnyAsync(cancellationToken))
        {
            return;
        }

        foreach (var (code, name) in new[] { ("OPS", "Operations"), ("IT", "Information Technology"), ("MKT", "Marketing"), ("FAC", "Facilities"), ("ARC", "Archive Unit") })
        {
            _departments[code] = (await departments.CreateAsync(new CreateReferenceItemRequest(code, name), cancellationToken)).Id;
        }

        foreach (var (code, name) in new[] { ("EQUIP", "Equipment"), ("SUPPLIES", "Office Supplies"), ("TRAVEL", "Travel"), ("TRAINING", "Training"), ("FURN", "Furniture") })
        {
            _categories[code] = (await categories.CreateAsync(new CreateReferenceItemRequest(code, name), cancellationToken)).Id;
        }

        var year = calendar.YearOf(timeProvider.Today());
        await BudgetAsync("OPS", "EQUIP", year, 50_000m, cancellationToken);
        await BudgetAsync("OPS", "SUPPLIES", year, 5_000m, cancellationToken);
        await BudgetAsync("OPS", "TRAVEL", year, 12_000m, cancellationToken);
        await BudgetAsync("OPS", "FURN", year, 4_000m, cancellationToken);
        await BudgetAsync("IT", "EQUIP", year, 80_000m, cancellationToken);
        await BudgetAsync("IT", "TRAINING", year, 10_000m, cancellationToken, threshold: 90);
        await BudgetAsync("MKT", "TRAVEL", year, 8_000m, cancellationToken);
        await BudgetAsync("FAC", "SUPPLIES", year, 3_000m, cancellationToken);
        await BudgetAsync("OPS", "EQUIP", year + 1, 55_000m, cancellationToken);

        var laptops = await DraftAsync("requester1", "OPS", "Laptops for new starters", year, cancellationToken, ("EQUIP", "Laptop", 3m, 1_450m));
        await As("requester1").SubmitAsync(laptops, cancellationToken);
        await As("approver1").ApproveAsync(laptops, new ApproveRequisitionRequest("Within budget"), cancellationToken);
        await As("buyer1").ConvertToOrderAsync(laptops, cancellationToken);

        var paper = await DraftAsync("requester1", "OPS", "Printer paper and toner", year, cancellationToken, ("SUPPLIES", "Paper box", 20m, 45.50m), ("SUPPLIES", "Toner cartridge", 4m, 120m));
        await As("requester1").SubmitAsync(paper, cancellationToken);
        await As("approver1").ApproveAsync(paper, new ApproveRequisitionRequest(null), cancellationToken);

        var servers = await DraftAsync("requester2", "IT", "Server replacement", year, cancellationToken, ("EQUIP", "Server", 1m, 62_000m), ("EQUIP", "Rack accessories", 2m, 1_000m));
        await As("requester2").SubmitAsync(servers, cancellationToken);

        var tradeFair = await DraftAsync("requester3", "MKT", "Trade fair travel", year, cancellationToken, ("TRAVEL", "Return flight", 2m, 3_400m));
        await As("requester3").SubmitAsync(tradeFair, cancellationToken);
        await As("approver1").ApproveAsync(tradeFair, new ApproveRequisitionRequest("Agreed at planning"), cancellationToken);
        await As("buyer1").ConvertToOrderAsync(tradeFair, cancellationToken);

        await DraftAsync("requester3", "MKT", "Client visit travel", year, cancellationToken, ("TRAVEL", "Return flight", 1m, 2_000m));

        var conference = await DraftAsync("requester1", "OPS", "Conference trip", year, cancellationToken, ("TRAVEL", "Conference package", 1m, 1_500m));
        await As("requester1").SubmitAsync(conference, cancellationToken);
        await As("approver1").RejectAsync(conference, new ReasonRequest("Not a priority this year"), cancellationToken);

        var course = await DraftAsync("requester2", "IT", "Certification course", year, cancellationToken, ("TRAINING", "Course seat", 3m, 800m));
        await As("requester2").SubmitAsync(course, cancellationToken);
        await As("approver1").ApproveAsync(course, new ApproveRequisitionRequest(null), cancellationToken);
        await As("requester2").CancelAsync(course, new ReasonRequest("Course postponed by the provider"), cancellationToken);

        await DraftAsync("requester4", "FAC", "Cleaning supplies", year, cancellationToken, ("SUPPLIES", "Cleaning kit", 30m, 15m));
        await DraftAsync("requester4", "FAC", "Site visit travel", year, cancellationToken, ("TRAVEL", "Train tickets", 2m, 150m));
        await DraftAsync("requester1", "OPS", "Workshop chairs", year, cancellationToken, ("FURN", "Chair", 6m, 250m));
        await categories.DeactivateAsync(_categories["FURN"], cancellationToken);

        var nextYear = await DraftAsync("requester1", "OPS", "Replacement laptops", year + 1, cancellationToken, ("EQUIP", "Laptop", 10m, 1_400m));
        await As("requester1").SubmitAsync(nextYear, cancellationToken);

        await departments.DeactivateAsync(_departments["ARC"], cancellationToken);
    }

    private Task BudgetAsync(string department, string category, int year, decimal amount, CancellationToken cancellationToken, int? threshold = null) =>
        budgets.CreateAsync(new CreateBudgetRequest(_departments[department], _categories[category], year, amount, threshold), cancellationToken);

    private async Task<int> DraftAsync(
        string requester,
        string department,
        string title,
        int year,
        CancellationToken cancellationToken,
        params (string Category, string Description, decimal Quantity, decimal UnitPrice)[] lines)
    {
        var request = new CreateRequisitionRequest(
            _departments[department],
            year,
            title,
            null,
            null,
            lines.Select(l => new RequisitionLineRequest(_categories[l.Category], l.Description, l.Quantity, l.UnitPrice)).ToList());
        return (await As(requester).CreateAsync(request, cancellationToken)).Id;
    }

    /// <summary>A requisition service acting as the named person, so that requests and approvals have different actors.</summary>
    private RequisitionService As(string actor) =>
        new(db, departments, categories, new SeedActor(actor), timeProvider, calendar);

    private sealed class SeedActor(string name) : ICurrentUser
    {
        public string Name { get; } = name;
    }
}
