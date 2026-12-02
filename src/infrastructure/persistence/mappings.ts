import { Budget, BudgetMovement, type BudgetMovementKind } from "../../domain/budgets/budget.js";
import { BudgetFigures } from "../../domain/budgets/budget-figures.js";
import { BudgetCategory, Department, type ReferenceItem } from "../../domain/reference/reference-item.js";
import { BudgetReservation, Requisition, RequisitionLine, type RequisitionStatus } from "../../domain/requisitions/requisition.js";
import type { AggregateMapping, ChildMapping } from "./change-tracker.js";
import { budgetMovements, budgetReservations, budgets, categories, departments, requisitionLines, requisitions } from "./schema.js";

type ReferenceRow = typeof departments.$inferSelect;
type BudgetRow = typeof budgets.$inferSelect;
type MovementRow = typeof budgetMovements.$inferSelect;
type RequisitionRow = typeof requisitions.$inferSelect;
type LineRow = typeof requisitionLines.$inferSelect;
type ReservationRow = typeof budgetReservations.$inferSelect;

function iso(moment: Date | null): string | null {
  return moment === null ? null : moment.toISOString();
}

function moment(value: string | null): Date | null {
  return value === null ? null : new Date(value);
}

function referenceRow(item: ReferenceItem) {
  return { code: item.code, name: item.name, isActive: item.isActive, createdAt: item.createdAt.toISOString() };
}

export const departmentMapping: AggregateMapping<Department> = { entityType: "Department", table: departments, row: referenceRow };

export const categoryMapping: AggregateMapping<BudgetCategory> = { entityType: "Category", table: categories, row: referenceRow };

export function restoreDepartment(row: ReferenceRow): Department {
  return Department.restore({ ...row, createdAt: new Date(row.createdAt) });
}

export function restoreCategory(row: ReferenceRow): BudgetCategory {
  return BudgetCategory.restore({ ...row, createdAt: new Date(row.createdAt) });
}

const movementMapping: ChildMapping<Budget> = {
  entityType: "BudgetMovement",
  table: budgetMovements,
  rows: (budget) =>
    budget.movements.map((m) => ({
      entity: m,
      row: {
        budgetId: budget.id,
        kind: m.kind,
        amount: m.amount,
        requisitionId: m.requisitionId,
        description: m.description,
        amountAfter: m.after.amount,
        reservedAfter: m.after.reserved,
        spentAfter: m.after.spent,
        occurredAt: m.occurredAt.toISOString(),
      },
    })),
};

export const budgetMapping: AggregateMapping<Budget> = {
  entityType: "Budget",
  table: budgets,
  row: (b) => ({
    departmentId: b.departmentId,
    categoryId: b.categoryId,
    financialYear: b.financialYear,
    amount: b.amount,
    reserved: b.reserved,
    spent: b.spent,
    warningThresholdPercent: b.warningThresholdPercent,
    thresholdReached: b.thresholdReached,
    createdAt: b.createdAt.toISOString(),
  }),
  children: [movementMapping],
};

export function restoreBudget(row: BudgetRow): Budget {
  return Budget.restore({ ...row, createdAt: new Date(row.createdAt) });
}

export function restoreMovement(row: MovementRow): BudgetMovement {
  return new BudgetMovement(
    row.id,
    row.kind as BudgetMovementKind,
    row.amount,
    row.requisitionId,
    row.description,
    new BudgetFigures(row.amountAfter, row.reservedAfter, row.spentAfter),
    new Date(row.occurredAt),
  );
}

const lineMapping: ChildMapping<Requisition> = {
  entityType: "RequisitionLine",
  table: requisitionLines,
  rows: (requisition) =>
    requisition.lines.map((l) => ({
      entity: l,
      row: {
        requisitionId: requisition.id,
        lineNumber: l.lineNumber,
        categoryId: l.categoryId,
        description: l.description,
        quantity: l.quantity,
        unitPrice: l.unitPrice,
        amount: l.amount,
      },
    })),
};

const reservationMapping: ChildMapping<Requisition> = {
  entityType: "BudgetReservation",
  table: budgetReservations,
  rows: (requisition) =>
    requisition.reservations.map((r) => ({
      entity: r,
      row: { requisitionId: requisition.id, budgetId: r.budgetId, categoryId: r.categoryId, amount: r.amount },
    })),
};

export const requisitionMapping: AggregateMapping<Requisition> = {
  entityType: "Requisition",
  table: requisitions,
  row: (r) => ({
    departmentId: r.departmentId,
    financialYear: r.financialYear,
    title: r.title,
    justification: r.justification,
    neededBy: r.neededBy,
    status: r.status,
    total: r.total,
    requestedBy: r.requestedBy,
    createdAt: r.createdAt.toISOString(),
    submittedBy: r.submittedBy,
    submittedAt: iso(r.submittedAt),
    approvedBy: r.approvedBy,
    approvedAt: iso(r.approvedAt),
    approvalComment: r.approvalComment,
    rejectedBy: r.rejectedBy,
    rejectedAt: iso(r.rejectedAt),
    rejectionReason: r.rejectionReason,
    cancelledBy: r.cancelledBy,
    cancelledAt: iso(r.cancelledAt),
    cancellationReason: r.cancellationReason,
    orderNumber: r.orderNumber,
    orderedBy: r.orderedBy,
    orderedAt: iso(r.orderedAt),
  }),
  children: [lineMapping, reservationMapping],
};

export function restoreRequisition(row: RequisitionRow, lines: readonly LineRow[], reservations: readonly ReservationRow[]): Requisition {
  return Requisition.restore(
    {
      ...row,
      status: row.status as RequisitionStatus,
      createdAt: new Date(row.createdAt),
      submittedAt: moment(row.submittedAt),
      approvedAt: moment(row.approvedAt),
      rejectedAt: moment(row.rejectedAt),
      cancelledAt: moment(row.cancelledAt),
      orderedAt: moment(row.orderedAt),
    },
    lines.map((l) => RequisitionLine.restore(l.id, l.lineNumber, l)),
    reservations.map((r) => new BudgetReservation(r.id, r.budgetId, r.categoryId, r.amount)),
  );
}
