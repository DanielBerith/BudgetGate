namespace BudgetGate.Domain.Common;

public static class Guard
{
    public static string Text(string? value, string field, int maxLength)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            throw new BusinessRuleException("required", $"{field} is required.");
        }

        var trimmed = value.Trim();
        if (trimmed.Length > maxLength)
        {
            throw new BusinessRuleException("too_long", $"{field} must be at most {maxLength} characters.");
        }

        return trimmed;
    }

    public static string? OptionalText(string? value, string field, int maxLength) =>
        string.IsNullOrWhiteSpace(value) ? null : Text(value, field, maxLength);

    /// <summary>Trims and upper-cases a code made of letters, digits and dashes.</summary>
    public static string Code(string? value, string field, int maxLength)
    {
        var code = Text(value, field, maxLength).ToUpperInvariant();
        if (!code.All(c => char.IsAsciiLetterOrDigit(c) || c == '-'))
        {
            throw new BusinessRuleException("invalid_code", $"{field} can only contain letters, digits and dashes.");
        }

        return code;
    }

    public static decimal NonNegativeAmount(decimal value, string field) =>
        value == 0m ? 0m : PositiveAmount(value, field);

    public static int Percentage(int value, string field)
    {
        if (value is < 1 or > 100)
        {
            throw new BusinessRuleException("invalid_percentage", $"{field} must be between 1 and 100.");
        }

        return value;
    }

    public static decimal PositiveAmount(decimal value, string field)
    {
        if (value <= 0m)
        {
            throw new BusinessRuleException("invalid_amount", $"{field} must be greater than zero.");
        }

        if (!Money.HasValidScale(value))
        {
            throw new BusinessRuleException("invalid_amount", $"{field} can have at most {Money.Decimals} decimals.");
        }

        return value;
    }
}
