namespace BudgetGate.Domain.Common;

/// <summary>A coded item of reference data, such as a department or a budget category, that can be switched off.</summary>
public abstract class ReferenceItem : Entity
{
    public const int CodeMaxLength = 20;
    public const int NameMaxLength = 100;

    protected ReferenceItem()
    {
    }

    protected ReferenceItem(string code, string name, DateTimeOffset now)
    {
        Code = Guard.Code(code, "Code", CodeMaxLength);
        Name = Guard.Text(name, "Name", NameMaxLength);
        IsActive = true;
        CreatedAt = now;
    }

    public string Code { get; private set; } = string.Empty;

    public string Name { get; private set; } = string.Empty;

    public bool IsActive { get; private set; }

    public DateTimeOffset CreatedAt { get; private set; }

    /// <summary>The kind of item in messages, such as "Department".</summary>
    protected abstract string Kind { get; }

    private string ErrorPrefix => Kind.ToLowerInvariant();

    public void Rename(string name) => Name = Guard.Text(name, "Name", NameMaxLength);

    public void Activate()
    {
        if (IsActive)
        {
            throw new BusinessRuleException($"{ErrorPrefix}_already_active", $"{Kind} {Code} is already active.");
        }

        IsActive = true;
    }

    /// <summary>Throws unless the item is active, for example before it is used in a new budget or requisition.</summary>
    public void EnsureActive()
    {
        if (!IsActive)
        {
            throw new BusinessRuleException($"{ErrorPrefix}_inactive", $"{Kind} {Code} is inactive.");
        }
    }

    protected void SwitchOff()
    {
        if (!IsActive)
        {
            throw new BusinessRuleException($"{ErrorPrefix}_already_inactive", $"{Kind} {Code} is already inactive.");
        }

        IsActive = false;
    }
}
