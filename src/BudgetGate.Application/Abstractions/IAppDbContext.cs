using BudgetGate.Domain.Auditing;
using BudgetGate.Domain.Budgets;
using BudgetGate.Domain.Categories;
using BudgetGate.Domain.Departments;
using BudgetGate.Domain.Requisitions;
using Microsoft.EntityFrameworkCore;

namespace BudgetGate.Application.Abstractions;

public interface IAppDbContext
{
    DbSet<Department> Departments { get; }

    DbSet<BudgetCategory> Categories { get; }

    DbSet<Budget> Budgets { get; }

    DbSet<BudgetMovement> BudgetMovements { get; }

    DbSet<Requisition> Requisitions { get; }

    DbSet<AuditEntry> AuditEntries { get; }

    Task<int> SaveChangesAsync(CancellationToken cancellationToken = default);

    /// <summary>Forgets every loaded entity and unsaved change, so that a retry starts from fresh data.</summary>
    void DiscardChanges();
}
