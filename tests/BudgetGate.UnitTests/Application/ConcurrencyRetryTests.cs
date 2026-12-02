using BudgetGate.Application.Abstractions;
using BudgetGate.Application.Common;
using BudgetGate.Domain.Auditing;
using BudgetGate.Domain.Budgets;
using BudgetGate.Domain.Categories;
using BudgetGate.Domain.Departments;
using BudgetGate.Domain.Requisitions;
using Microsoft.EntityFrameworkCore;

namespace BudgetGate.UnitTests.Application;

public class ConcurrencyRetryTests
{
    private readonly CountingContext _db = new();

    private static ConcurrencyConflictException Conflict() => new(new InvalidOperationException("stale"));

    [Fact]
    public async Task Operation_that_succeeds_runs_once()
    {
        var calls = 0;

        var result = await ConcurrencyRetry.RunAsync(_db, () => Task.FromResult(++calls));

        Assert.Equal((1, 1, 0), (result, calls, _db.Discards));
    }

    [Fact]
    public async Task Conflict_discards_the_loaded_data_and_tries_again()
    {
        var calls = 0;

        var result = await ConcurrencyRetry.RunAsync(_db, () => ++calls < 3 ? throw Conflict() : Task.FromResult("saved"));

        Assert.Equal(("saved", 3, 2), (result, calls, _db.Discards));
    }

    [Fact]
    public async Task Gives_up_after_the_last_attempt()
    {
        var calls = 0;

        await Assert.ThrowsAsync<ConcurrencyConflictException>(() => ConcurrencyRetry.RunAsync<int>(_db, () =>
        {
            calls++;
            throw Conflict();
        }));

        Assert.Equal((ConcurrencyRetry.MaxAttempts, ConcurrencyRetry.MaxAttempts - 1), (calls, _db.Discards));
    }

    [Fact]
    public async Task Other_failures_are_not_retried()
    {
        var calls = 0;

        await Assert.ThrowsAsync<ConflictException>(() => ConcurrencyRetry.RunAsync<int>(_db, () =>
        {
            calls++;
            throw new ConflictException("duplicate");
        }));

        Assert.Equal((1, 0), (calls, _db.Discards));
    }

    /// <summary>Counts discards; the retry helper never touches the sets.</summary>
    private sealed class CountingContext : IAppDbContext
    {
        public int Discards { get; private set; }

        public DbSet<Department> Departments => throw new NotSupportedException();

        public DbSet<BudgetCategory> Categories => throw new NotSupportedException();

        public DbSet<Budget> Budgets => throw new NotSupportedException();

        public DbSet<BudgetMovement> BudgetMovements => throw new NotSupportedException();

        public DbSet<Requisition> Requisitions => throw new NotSupportedException();

        public DbSet<AuditEntry> AuditEntries => throw new NotSupportedException();

        public Task<int> SaveChangesAsync(CancellationToken cancellationToken = default) => throw new NotSupportedException();

        public void DiscardChanges() => Discards++;
    }
}
