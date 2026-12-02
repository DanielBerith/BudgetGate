using BudgetGate.Domain.Common;

namespace BudgetGate.Domain.Requisitions;

/// <summary>One item on a requisition. The amount is quantity × unit price, rounded to cents.</summary>
public sealed class RequisitionLine : Entity
{
    public const int DescriptionMaxLength = 200;
    public const decimal MaxQuantity = 1_000_000m;
    public const decimal MaxUnitPrice = 100_000_000m;

    private RequisitionLine()
    {
    }

    internal RequisitionLine(int lineNumber, RequisitionLineDetails details)
    {
        LineNumber = lineNumber;
        Change(details);
    }

    public int RequisitionId { get; private set; }

    public int LineNumber { get; private set; }

    public int CategoryId { get; private set; }

    public string Description { get; private set; } = string.Empty;

    public decimal Quantity { get; private set; }

    public decimal UnitPrice { get; private set; }

    public decimal Amount { get; private set; }

    public static decimal AmountFor(decimal quantity, decimal unitPrice) => Money.Round(quantity * unitPrice);

    internal void Change(RequisitionLineDetails details)
    {
        Guard.PositiveAmount(details.Quantity, "Quantity");
        Guard.PositiveAmount(details.UnitPrice, "Unit price");
        if (details.Quantity > MaxQuantity)
        {
            throw new BusinessRuleException("invalid_quantity", $"Quantity must be at most {Money.Format(MaxQuantity)}.");
        }

        if (details.UnitPrice > MaxUnitPrice)
        {
            throw new BusinessRuleException("invalid_amount", $"Unit price must be at most {Money.Format(MaxUnitPrice)}.");
        }

        var amount = AmountFor(details.Quantity, details.UnitPrice);
        if (amount == 0m)
        {
            throw new BusinessRuleException("invalid_amount", "The line amount rounds to zero; increase the quantity or the unit price.");
        }

        CategoryId = details.CategoryId;
        Description = Guard.Text(details.Description, "Description", DescriptionMaxLength);
        Quantity = details.Quantity;
        UnitPrice = details.UnitPrice;
        Amount = amount;
    }
}

public sealed record RequisitionLineDetails(int CategoryId, string Description, decimal Quantity, decimal UnitPrice);

/// <summary>Money a submitted requisition holds in one budget. It is released or spent as a whole.</summary>
public sealed record BudgetReservation(int BudgetId, int CategoryId, decimal Amount);
