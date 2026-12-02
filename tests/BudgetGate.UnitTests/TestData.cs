using System.Reflection;
using BudgetGate.Domain.Budgets;
using BudgetGate.Domain.Common;
using BudgetGate.Domain.Requisitions;

namespace BudgetGate.UnitTests;

internal static class TestData
{
    public const int Operations = 1;
    public const int Marketing = 2;
    public const int Equipment = 10;
    public const int Travel = 11;
    public const int Supplies = 12;

    /// <summary>Financial year 2025 runs from 1 April 2025 to 31 March 2026; the test date is near its end.</summary>
    public const int Year = 2025;

    public static readonly DateTimeOffset Now = new(2026, 3, 16, 9, 0, 0, TimeSpan.Zero);
    public static readonly DateOnly Today = new(2026, 3, 16);
    public static readonly FinancialYearCalendar Calendar = new(4);

    public static T WithId<T>(T entity, int id)
        where T : Entity
    {
        typeof(Entity).GetProperty(nameof(Entity.Id), BindingFlags.Instance | BindingFlags.Public)!.SetValue(entity, id);
        return entity;
    }

    public static Budget Budget(int id, int category = Equipment, decimal amount = 10_000m, int threshold = 80, int department = Operations, int year = Year) =>
        WithId(new Budget(department, category, year, amount, threshold, Now), id);

    public static RequisitionLineDetails Line(int category = Equipment, decimal quantity = 1m, decimal unitPrice = 1_000m, string description = "Item") =>
        new(category, description, quantity, unitPrice);

    public static Requisition Draft(int id = 100, int department = Operations, int year = Year, params RequisitionLineDetails[] lines)
    {
        var requisition = WithId(new Requisition(department, year, "Sample requisition", null, null, "requester1", Now), id);
        foreach (var line in lines)
        {
            requisition.AddLine(line);
        }

        return requisition;
    }

    /// <summary>A requisition submitted by requester1 against <paramref name="budgets"/>.</summary>
    public static Requisition Submitted(IReadOnlyList<Budget> budgets, params RequisitionLineDetails[] lines)
    {
        var requisition = Draft(lines: lines.Length == 0 ? [Line()] : lines);
        requisition.Submit(budgets, Year, "requester1", Now);
        return requisition;
    }

    public static Requisition Approved(IReadOnlyList<Budget> budgets, params RequisitionLineDetails[] lines)
    {
        var requisition = Submitted(budgets, lines);
        requisition.Approve("approver1", null, Now);
        return requisition;
    }
}
