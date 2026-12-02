using BudgetGate.Application.Abstractions;
using BudgetGate.Application.Common;
using BudgetGate.Domain.Categories;
using BudgetGate.Domain.Common;
using BudgetGate.Domain.Departments;
using BudgetGate.Domain.Requisitions;
using Microsoft.EntityFrameworkCore;

namespace BudgetGate.Application.Reference;

/// <summary>Listing, creating, renaming and switching on and off of one kind of reference data.</summary>
public interface IReferenceItemService
{
    Task<PagedResult<ReferenceItemDto>> ListAsync(ReferenceItemQuery query, CancellationToken cancellationToken);

    Task<ReferenceItemDto> GetAsync(int id, CancellationToken cancellationToken);

    Task<ReferenceItemDto> CreateAsync(CreateReferenceItemRequest request, CancellationToken cancellationToken);

    Task<ReferenceItemDto> RenameAsync(int id, RenameReferenceItemRequest request, CancellationToken cancellationToken);

    Task<ReferenceItemDto> ActivateAsync(int id, CancellationToken cancellationToken);

    Task<ReferenceItemDto> DeactivateAsync(int id, CancellationToken cancellationToken);
}

public abstract class ReferenceItemService<TItem>(IAppDbContext db, TimeProvider timeProvider) : IReferenceItemService
    where TItem : ReferenceItem
{
    public abstract string EntityName { get; }

    protected IAppDbContext Db => db;

    protected abstract DbSet<TItem> Items { get; }

    public async Task<PagedResult<ReferenceItemDto>> ListAsync(ReferenceItemQuery query, CancellationToken cancellationToken)
    {
        ReferenceItemValidator.Validate(query).ThrowIfInvalid();

        var items = Items.AsNoTracking();
        if (!string.IsNullOrWhiteSpace(query.Search))
        {
            var pattern = SearchPattern.Contains(query.Search);
            items = items.Where(i =>
                EF.Functions.Like(i.Code, pattern, SearchPattern.EscapeCharacter)
                || EF.Functions.Like(i.Name, pattern, SearchPattern.EscapeCharacter));
        }

        if (query.IsActive is { } isActive)
        {
            items = items.Where(i => i.IsActive == isActive);
        }

        return await items.OrderBy(i => i.Code).ToPagedResultAsync(query, ReferenceItemDto.From, cancellationToken);
    }

    public async Task<ReferenceItemDto> GetAsync(int id, CancellationToken cancellationToken) =>
        ReferenceItemDto.From(await Items.AsNoTracking().FindRequiredAsync(id, EntityName, cancellationToken));

    public async Task<ReferenceItemDto> CreateAsync(CreateReferenceItemRequest request, CancellationToken cancellationToken)
    {
        ReferenceItemValidator.Validate(request).ThrowIfInvalid();

        var item = Create(request.Code!, request.Name!, timeProvider.GetUtcNow());
        if (await Items.AnyAsync(i => i.Code == item.Code, cancellationToken))
        {
            throw new ConflictException($"{EntityName} code {item.Code} is already in use.");
        }

        Items.Add(item);
        await db.SaveChangesAsync(cancellationToken);
        return ReferenceItemDto.From(item);
    }

    public async Task<ReferenceItemDto> RenameAsync(int id, RenameReferenceItemRequest request, CancellationToken cancellationToken)
    {
        ReferenceItemValidator.Validate(request).ThrowIfInvalid();

        var item = await Items.FindRequiredAsync(id, EntityName, cancellationToken);
        item.Rename(request.Name!);
        await db.SaveChangesAsync(cancellationToken);
        return ReferenceItemDto.From(item);
    }

    public async Task<ReferenceItemDto> ActivateAsync(int id, CancellationToken cancellationToken)
    {
        var item = await Items.FindRequiredAsync(id, EntityName, cancellationToken);
        item.Activate();
        await db.SaveChangesAsync(cancellationToken);
        return ReferenceItemDto.From(item);
    }

    public async Task<ReferenceItemDto> DeactivateAsync(int id, CancellationToken cancellationToken)
    {
        var item = await Items.FindRequiredAsync(id, EntityName, cancellationToken);
        await DeactivateAsync(item, cancellationToken);
        await db.SaveChangesAsync(cancellationToken);
        return ReferenceItemDto.From(item);
    }

    /// <summary>Loads an item that a new budget or requisition is about to use, and checks that it is active.</summary>
    public async Task<TItem> RequireActiveAsync(int id, CancellationToken cancellationToken)
    {
        var item = await Items.AsNoTracking().FindRequiredAsync(id, EntityName, cancellationToken);
        item.EnsureActive();
        return item;
    }

    protected abstract TItem Create(string code, string name, DateTimeOffset now);

    protected abstract Task DeactivateAsync(TItem item, CancellationToken cancellationToken);
}

public sealed class DepartmentService(IAppDbContext db, TimeProvider timeProvider)
    : ReferenceItemService<Department>(db, timeProvider)
{
    public const string Name = "Department";

    public override string EntityName => Name;

    protected override DbSet<Department> Items => Db.Departments;

    protected override Department Create(string code, string name, DateTimeOffset now) => new(code, name, now);

    protected override async Task DeactivateAsync(Department item, CancellationToken cancellationToken)
    {
        var holdingBudget = await Db.Requisitions.CountAsync(
            r => r.DepartmentId == item.Id && (r.Status == RequisitionStatus.Submitted || r.Status == RequisitionStatus.Approved),
            cancellationToken);
        item.Deactivate(holdingBudget);
    }
}

public sealed class CategoryService(IAppDbContext db, TimeProvider timeProvider)
    : ReferenceItemService<BudgetCategory>(db, timeProvider)
{
    public const string Name = "Category";

    public override string EntityName => Name;

    protected override DbSet<BudgetCategory> Items => Db.Categories;

    protected override BudgetCategory Create(string code, string name, DateTimeOffset now) => new(code, name, now);

    protected override Task DeactivateAsync(BudgetCategory item, CancellationToken cancellationToken)
    {
        item.Deactivate();
        return Task.CompletedTask;
    }
}
