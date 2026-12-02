using BudgetGate.Application.Common;
using BudgetGate.Domain.Common;

namespace BudgetGate.Application.Reference;

/// <summary>A department or a budget category.</summary>
public sealed record ReferenceItemDto(int Id, string Code, string Name, bool IsActive, DateTimeOffset CreatedAt)
{
    public static ReferenceItemDto From(ReferenceItem item) => new(item.Id, item.Code, item.Name, item.IsActive, item.CreatedAt);
}

public sealed record CreateReferenceItemRequest(string? Code, string? Name);

public sealed record RenameReferenceItemRequest(string? Name);

public sealed record ReferenceItemQuery(string? Search = null, bool? IsActive = null, int? Page = null, int? PageSize = null) : IPagedQuery;
