using BudgetGate.Domain.Categories;
using BudgetGate.Domain.Common;
using BudgetGate.Domain.Departments;
using static BudgetGate.UnitTests.TestData;

namespace BudgetGate.UnitTests.Domain;

public class ReferenceItemTests
{
    private static Department Department(string code = "OPS") => new(code, "Operations", Now);

    [Fact]
    public void Code_is_trimmed_and_upper_cased()
    {
        var department = new Department(" ops-1 ", " Operations ", Now);

        Assert.Equal(("OPS-1", "Operations", true, Now), (department.Code, department.Name, department.IsActive, department.CreatedAt));
    }

    [Theory]
    [InlineData("OPS 1", "invalid_code")]
    [InlineData("OPS_1", "invalid_code")]
    [InlineData("", "required")]
    [InlineData("ABCDEFGHIJKLMNOPQRSTU", "too_long")]
    public void Code_is_checked(string code, string error)
    {
        Assert.Equal(error, Assert.Throws<BusinessRuleException>(() => Department(code)).Code);
    }

    [Fact]
    public void Rename_changes_only_the_name()
    {
        var department = Department();

        department.Rename("Operations and Logistics");

        Assert.Equal(("OPS", "Operations and Logistics"), (department.Code, department.Name));
    }

    [Fact]
    public void Department_without_open_requisitions_can_be_switched_off_and_on()
    {
        var department = Department();

        department.Deactivate(0);
        Assert.False(department.IsActive);
        department.Activate();
        Assert.True(department.IsActive);
    }

    [Theory]
    [InlineData(1, "Department OPS has 1 requisition holding budget and cannot be deactivated.")]
    [InlineData(3, "Department OPS has 3 requisitions holding budget and cannot be deactivated.")]
    public void Department_holding_budget_stays_active(int open, string message)
    {
        var department = Department();

        var exception = Assert.Throws<BusinessRuleException>(() => department.Deactivate(open));

        Assert.Equal(("department_has_open_requisitions", message), (exception.Code, exception.Message));
        Assert.True(department.IsActive);
    }

    [Fact]
    public void Switching_twice_is_refused()
    {
        var department = Department();
        var category = new BudgetCategory("TRAVEL", "Travel", Now);

        Assert.Equal("department_already_active", Assert.Throws<BusinessRuleException>(department.Activate).Code);
        department.Deactivate(0);
        Assert.Equal("department_already_inactive", Assert.Throws<BusinessRuleException>(() => department.Deactivate(0)).Code);
        category.Deactivate();
        Assert.Equal("category_already_inactive", Assert.Throws<BusinessRuleException>(category.Deactivate).Code);
    }

    [Fact]
    public void Inactive_items_cannot_be_used()
    {
        var department = Department();
        var category = new BudgetCategory("travel", "Travel", Now);
        department.EnsureActive();

        department.Deactivate(0);
        category.Deactivate();

        var departmentError = Assert.Throws<BusinessRuleException>(department.EnsureActive);
        var categoryError = Assert.Throws<BusinessRuleException>(category.EnsureActive);
        Assert.Equal(("department_inactive", "Department OPS is inactive."), (departmentError.Code, departmentError.Message));
        Assert.Equal(("category_inactive", "Category TRAVEL is inactive."), (categoryError.Code, categoryError.Message));
    }
}

public class MoneyAndGuardTests
{
    [Theory]
    [InlineData(1.005, 1.01)]
    [InlineData(1.004, 1.00)]
    [InlineData(-1.005, -1.01)]
    public void Money_rounds_half_away_from_zero(decimal value, decimal expected)
    {
        Assert.Equal(expected, Money.Round(value));
    }

    [Fact]
    public void Money_formats_with_two_decimals_whatever_the_culture()
    {
        var culture = System.Globalization.CultureInfo.CurrentCulture;
        try
        {
            System.Globalization.CultureInfo.CurrentCulture = new System.Globalization.CultureInfo("fr-FR");
            Assert.Equal("1234.50", Money.Format(1_234.5m));
        }
        finally
        {
            System.Globalization.CultureInfo.CurrentCulture = culture;
        }
    }

    [Theory]
    [InlineData(1)]
    [InlineData(100)]
    public void Percentage_accepts_one_to_a_hundred(int value)
    {
        Assert.Equal(value, Guard.Percentage(value, "Threshold"));
    }

    [Fact]
    public void Percentage_message_names_the_field()
    {
        Assert.Equal("Threshold must be between 1 and 100.", Assert.Throws<BusinessRuleException>(() => Guard.Percentage(0, "Threshold")).Message);
    }

    [Fact]
    public void Non_negative_amount_allows_zero_but_checks_cents()
    {
        Assert.Equal(0m, Guard.NonNegativeAmount(0m, "Amount"));
        Assert.Equal(12.34m, Guard.NonNegativeAmount(12.34m, "Amount"));
        Assert.Equal("invalid_amount", Assert.Throws<BusinessRuleException>(() => Guard.NonNegativeAmount(0.001m, "Amount")).Code);
    }

    [Fact]
    public void Optional_text_turns_blanks_into_null()
    {
        Assert.Null(Guard.OptionalText(" ", "Comment", 5));
        Assert.Equal("ok", Guard.OptionalText(" ok ", "Comment", 5));
    }
}
