using System.Text.RegularExpressions;
using BudgetGate.Application.Common;
using BudgetGate.Domain.Common;

namespace BudgetGate.Application.Reference;

public static partial class ReferenceItemValidator
{
    public const int SearchMaxLength = 100;

    public static ValidationResult Validate(CreateReferenceItemRequest request) => new ValidationBuilder()
        .Required(request.Code, "code", ReferenceItem.CodeMaxLength)
        .Matches(request.Code, "code", CodePattern(), "Can only contain letters, digits and dashes.")
        .Required(request.Name, "name", ReferenceItem.NameMaxLength)
        .Build();

    public static ValidationResult Validate(RenameReferenceItemRequest request) => new ValidationBuilder()
        .Required(request.Name, "name", ReferenceItem.NameMaxLength)
        .Build();

    public static ValidationResult Validate(ReferenceItemQuery query) => new ValidationBuilder()
        .Optional(query.Search, "search", SearchMaxLength)
        .Paging(query)
        .Build();

    [GeneratedRegex("^[A-Za-z0-9-]+$")]
    private static partial Regex CodePattern();
}
