import { index, integer, real, sqliteTable, text, uniqueIndex } from "drizzle-orm/sqlite-core";

export const auditEntries = sqliteTable(
  "audit_entries",
  {
    id: integer("id").primaryKey({ autoIncrement: true }),
    entityType: text("entity_type").notNull(),
    entityId: text("entity_id").notNull(),
    action: text("action").notNull(),
    summary: text("summary").notNull(),
    changes: text("changes").notNull(),
    actor: text("actor").notNull(),
    occurredAt: text("occurred_at").notNull(),
  },
  (t) => [index("ix_audit_entries_entity").on(t.entityType, t.entityId), index("ix_audit_entries_occurred_at").on(t.occurredAt)],
);

const referenceColumns = () => ({
  id: integer("id").primaryKey({ autoIncrement: true }),
  version: integer("version").notNull(),
  code: text("code").notNull(),
  name: text("name").notNull(),
  isActive: integer("is_active", { mode: "boolean" }).notNull(),
  createdAt: text("created_at").notNull(),
});

export const departments = sqliteTable("departments", referenceColumns(), (t) => [uniqueIndex("ux_departments_code").on(t.code)]);

export const categories = sqliteTable("categories", referenceColumns(), (t) => [uniqueIndex("ux_categories_code").on(t.code)]);

export const budgets = sqliteTable(
  "budgets",
  {
    id: integer("id").primaryKey({ autoIncrement: true }),
    version: integer("version").notNull(),
    departmentId: integer("department_id")
      .notNull()
      .references(() => departments.id),
    categoryId: integer("category_id")
      .notNull()
      .references(() => categories.id),
    financialYear: integer("financial_year").notNull(),
    amount: real("amount").notNull(),
    reserved: real("reserved").notNull(),
    spent: real("spent").notNull(),
    warningThresholdPercent: integer("warning_threshold_percent").notNull(),
    thresholdReached: integer("threshold_reached", { mode: "boolean" }).notNull(),
    createdAt: text("created_at").notNull(),
  },
  (t) => [
    uniqueIndex("ux_budgets_department_category_year").on(t.departmentId, t.categoryId, t.financialYear),
    index("ix_budgets_financial_year").on(t.financialYear),
  ],
);

export const budgetMovements = sqliteTable(
  "budget_movements",
  {
    id: integer("id").primaryKey({ autoIncrement: true }),
    budgetId: integer("budget_id")
      .notNull()
      .references(() => budgets.id),
    kind: text("kind").notNull(),
    amount: real("amount").notNull(),
    requisitionId: integer("requisition_id"),
    description: text("description").notNull(),
    amountAfter: real("amount_after").notNull(),
    reservedAfter: real("reserved_after").notNull(),
    spentAfter: real("spent_after").notNull(),
    occurredAt: text("occurred_at").notNull(),
  },
  (t) => [index("ix_budget_movements_budget").on(t.budgetId)],
);

export const requisitions = sqliteTable(
  "requisitions",
  {
    id: integer("id").primaryKey({ autoIncrement: true }),
    version: integer("version").notNull(),
    departmentId: integer("department_id")
      .notNull()
      .references(() => departments.id),
    financialYear: integer("financial_year").notNull(),
    title: text("title").notNull(),
    justification: text("justification"),
    neededBy: text("needed_by"),
    status: text("status").notNull(),
    total: real("total").notNull(),
    requestedBy: text("requested_by").notNull(),
    createdAt: text("created_at").notNull(),
    submittedBy: text("submitted_by"),
    submittedAt: text("submitted_at"),
    approvedBy: text("approved_by"),
    approvedAt: text("approved_at"),
    approvalComment: text("approval_comment"),
    rejectedBy: text("rejected_by"),
    rejectedAt: text("rejected_at"),
    rejectionReason: text("rejection_reason"),
    cancelledBy: text("cancelled_by"),
    cancelledAt: text("cancelled_at"),
    cancellationReason: text("cancellation_reason"),
    orderNumber: text("order_number"),
    orderedBy: text("ordered_by"),
    orderedAt: text("ordered_at"),
  },
  (t) => [
    index("ix_requisitions_department_status").on(t.departmentId, t.status),
    index("ix_requisitions_financial_year").on(t.financialYear),
    uniqueIndex("ux_requisitions_order_number").on(t.orderNumber),
  ],
);

export const requisitionLines = sqliteTable(
  "requisition_lines",
  {
    id: integer("id").primaryKey({ autoIncrement: true }),
    requisitionId: integer("requisition_id")
      .notNull()
      .references(() => requisitions.id),
    lineNumber: integer("line_number").notNull(),
    categoryId: integer("category_id")
      .notNull()
      .references(() => categories.id),
    description: text("description").notNull(),
    quantity: real("quantity").notNull(),
    unitPrice: real("unit_price").notNull(),
    amount: real("amount").notNull(),
  },
  (t) => [uniqueIndex("ux_requisition_lines_number").on(t.requisitionId, t.lineNumber)],
);

export const budgetReservations = sqliteTable(
  "budget_reservations",
  {
    id: integer("id").primaryKey({ autoIncrement: true }),
    requisitionId: integer("requisition_id")
      .notNull()
      .references(() => requisitions.id),
    budgetId: integer("budget_id")
      .notNull()
      .references(() => budgets.id),
    categoryId: integer("category_id").notNull(),
    amount: real("amount").notNull(),
  },
  (t) => [index("ix_budget_reservations_requisition").on(t.requisitionId), index("ix_budget_reservations_budget").on(t.budgetId)],
);
