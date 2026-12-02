using BudgetGate.Domain.Auditing;
using BudgetGate.Domain.Budgets;
using BudgetGate.Domain.Categories;
using BudgetGate.Domain.Common;
using BudgetGate.Domain.Departments;
using BudgetGate.Domain.Requisitions;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace BudgetGate.Infrastructure.Persistence.Configurations;

internal static class ReferenceItemMapping
{
    public static void Map<TItem>(EntityTypeBuilder<TItem> builder, string table)
        where TItem : ReferenceItem
    {
        builder.ToTable(table);
        builder.Property(i => i.Code).HasMaxLength(ReferenceItem.CodeMaxLength).IsRequired();
        builder.Property(i => i.Name).HasMaxLength(ReferenceItem.NameMaxLength).IsRequired();
        builder.HasIndex(i => i.Code).IsUnique();
    }
}

internal sealed class DepartmentConfiguration : IEntityTypeConfiguration<Department>
{
    public void Configure(EntityTypeBuilder<Department> builder) => ReferenceItemMapping.Map(builder, "Departments");
}

internal sealed class BudgetCategoryConfiguration : IEntityTypeConfiguration<BudgetCategory>
{
    public void Configure(EntityTypeBuilder<BudgetCategory> builder) => ReferenceItemMapping.Map(builder, "Categories");
}

internal sealed class BudgetConfiguration : IEntityTypeConfiguration<Budget>
{
    public void Configure(EntityTypeBuilder<Budget> builder)
    {
        builder.ToTable("Budgets");
        builder.HasOne<Department>().WithMany().HasForeignKey(b => b.DepartmentId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<BudgetCategory>().WithMany().HasForeignKey(b => b.CategoryId).OnDelete(DeleteBehavior.Restrict);
        builder.Ignore(b => b.Figures);
        builder.Ignore(b => b.Available);
        builder.HasMany(b => b.Movements).WithOne().HasForeignKey(m => m.BudgetId).OnDelete(DeleteBehavior.Cascade);
        builder.Navigation(b => b.Movements).UsePropertyAccessMode(PropertyAccessMode.Field);
        builder.HasIndex(b => new { b.DepartmentId, b.CategoryId, b.FinancialYear }).IsUnique();
        builder.HasIndex(b => b.FinancialYear);
    }
}

internal sealed class BudgetMovementConfiguration : IEntityTypeConfiguration<BudgetMovement>
{
    public void Configure(EntityTypeBuilder<BudgetMovement> builder)
    {
        builder.ToTable("BudgetMovements");
        builder.Property(m => m.Kind).HasConversion<string>().HasMaxLength(20);
        builder.Property(m => m.Description).HasMaxLength(BudgetMovement.DescriptionMaxLength).IsRequired();
        builder.Ignore(m => m.FiguresAfter);
        builder.HasIndex(m => m.RequisitionId);
    }
}

internal sealed class RequisitionConfiguration : IEntityTypeConfiguration<Requisition>
{
    public void Configure(EntityTypeBuilder<Requisition> builder)
    {
        builder.ToTable("Requisitions");
        builder.HasOne<Department>().WithMany().HasForeignKey(r => r.DepartmentId).OnDelete(DeleteBehavior.Restrict);
        builder.Property(r => r.Status).HasConversion<string>().HasMaxLength(20);
        builder.Property(r => r.Title).HasMaxLength(Requisition.TitleMaxLength).IsRequired();
        builder.Property(r => r.Justification).HasMaxLength(Requisition.JustificationMaxLength);
        builder.Property(r => r.RequestedBy).HasMaxLength(Requisition.ActorMaxLength).IsRequired();
        builder.Property(r => r.SubmittedBy).HasMaxLength(Requisition.ActorMaxLength);
        builder.Property(r => r.ApprovedBy).HasMaxLength(Requisition.ActorMaxLength);
        builder.Property(r => r.ApprovalComment).HasMaxLength(Requisition.ReasonMaxLength);
        builder.Property(r => r.RejectedBy).HasMaxLength(Requisition.ActorMaxLength);
        builder.Property(r => r.RejectionReason).HasMaxLength(Requisition.ReasonMaxLength);
        builder.Property(r => r.CancelledBy).HasMaxLength(Requisition.ActorMaxLength);
        builder.Property(r => r.CancellationReason).HasMaxLength(Requisition.ReasonMaxLength);
        builder.Property(r => r.OrderNumber).HasMaxLength(30);
        builder.Property(r => r.OrderedBy).HasMaxLength(Requisition.ActorMaxLength);
        builder.Ignore(r => r.AllowedTransitions);
        builder.Ignore(r => r.Demands);
        builder.Ignore(r => r.CategoryIds);
        builder.HasMany(r => r.Lines).WithOne().HasForeignKey(l => l.RequisitionId).OnDelete(DeleteBehavior.Cascade);
        builder.Navigation(r => r.Lines).UsePropertyAccessMode(PropertyAccessMode.Field);
        builder.OwnsMany(r => r.Reservations, reservation =>
        {
            reservation.ToTable("BudgetReservations");
            reservation.WithOwner().HasForeignKey("RequisitionId");
            reservation.Property<int>("Id");
            reservation.HasKey("Id");
            reservation.HasOne<Budget>().WithMany().HasForeignKey(r => r.BudgetId).OnDelete(DeleteBehavior.Restrict);
        });
        builder.Navigation(r => r.Reservations).UsePropertyAccessMode(PropertyAccessMode.Field);
        builder.HasIndex(r => r.Status);
        builder.HasIndex(r => new { r.DepartmentId, r.FinancialYear });
        builder.HasIndex(r => r.OrderNumber).IsUnique();
    }
}

internal sealed class RequisitionLineConfiguration : IEntityTypeConfiguration<RequisitionLine>
{
    public void Configure(EntityTypeBuilder<RequisitionLine> builder)
    {
        builder.ToTable("RequisitionLines");
        builder.HasOne<BudgetCategory>().WithMany().HasForeignKey(l => l.CategoryId).OnDelete(DeleteBehavior.Restrict);
        builder.Property(l => l.Description).HasMaxLength(RequisitionLine.DescriptionMaxLength).IsRequired();
        builder.HasIndex(l => new { l.RequisitionId, l.LineNumber }).IsUnique();
    }
}

internal sealed class AuditEntryConfiguration : IEntityTypeConfiguration<AuditEntry>
{
    public void Configure(EntityTypeBuilder<AuditEntry> builder)
    {
        builder.ToTable("AuditEntries");
        builder.Property(e => e.EntityType).HasMaxLength(AuditEntry.EntityTypeMaxLength).IsRequired();
        builder.Property(e => e.EntityId).HasMaxLength(50).IsRequired();
        builder.Property(e => e.Action).HasConversion<string>().HasMaxLength(20);
        builder.Property(e => e.Summary).HasMaxLength(AuditEntry.SummaryMaxLength).IsRequired();
        builder.Property(e => e.Changes).IsRequired();
        builder.Property(e => e.Actor).HasMaxLength(AuditEntry.ActorMaxLength).IsRequired();
        builder.HasIndex(e => new { e.EntityType, e.EntityId });
        builder.HasIndex(e => e.OccurredAt);
    }
}
