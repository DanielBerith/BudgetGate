import { and, asc, desc, eq, gte, inArray, lt, lte, or, type SQL } from "drizzle-orm";
import { paged, pageWindow, type Paged } from "../../application/common/paging.js";
import type {
  BudgetFilter,
  BudgetRepository,
  MovementFilter,
  ReferenceItemFilter,
  ReferenceItemRepository,
  Repositories,
  RequisitionFilter,
  RequisitionRepository,
} from "../../application/repositories.js";
import type { Budget, BudgetMovement } from "../../domain/budgets/budget.js";
import { addDays, startOfDay } from "../../domain/common/dates.js";
import type { BudgetCategory, Department, ReferenceItem } from "../../domain/reference/reference-item.js";
import type { Requisition } from "../../domain/requisitions/requisition.js";
import { SqliteAuditRepository } from "./audit-repository.js";
import type { AggregateMapping } from "./change-tracker.js";
import {
  budgetMapping,
  categoryMapping,
  departmentMapping,
  requisitionMapping,
  restoreBudget,
  restoreCategory,
  restoreDepartment,
  restoreMovement,
  restoreRequisition,
} from "./mappings.js";
import { contains, countRows, equalsIgnoringCase, groupBy, Repository } from "./repository.js";
import { budgetMovements, budgetReservations, budgets, categories, departments, requisitionLines, requisitions } from "./schema.js";
import type { RepositoryContext } from "./unit-of-work.js";

type ReferenceTable = typeof departments;
type ReferenceRow = typeof departments.$inferSelect;
type RequisitionRow = typeof requisitions.$inferSelect;

function where(conditions: (SQL | undefined)[]): SQL | undefined {
  const present = conditions.filter((c): c is SQL => c !== undefined);
  return present.length > 0 ? and(...present) : undefined;
}

class SqliteReferenceItemRepository<T extends ReferenceItem> extends Repository<T> implements ReferenceItemRepository<T> {
  protected readonly mapping: AggregateMapping<T>;
  readonly #table: ReferenceTable;
  readonly #restore: (row: ReferenceRow) => T;

  constructor(context: RepositoryContext, table: ReferenceTable, mapping: AggregateMapping<T>, restore: (row: ReferenceRow) => T) {
    super(context);
    this.#table = table;
    this.mapping = mapping;
    this.#restore = restore;
  }

  get(id: number): T | undefined {
    const row = this.db.select().from(this.#table).where(eq(this.#table.id, id)).get();
    return row ? this.loaded(row.id, () => this.#restore(row)) : undefined;
  }

  byIds(ids: Iterable<number>): Map<number, T> {
    const wanted = [...new Set(ids)];
    if (wanted.length === 0) {
      return new Map();
    }
    const rows = this.db.select().from(this.#table).where(inArray(this.#table.id, wanted)).all();
    return new Map(rows.map((row) => [row.id, this.loaded(row.id, () => this.#restore(row))]));
  }

  codeTaken(code: string): boolean {
    return countRows(this.db, this.#table, eq(this.#table.code, code)) > 0;
  }

  list(filter: ReferenceItemFilter): Paged<T> {
    const table = this.#table;
    const condition = where([
      filter.search ? or(contains(table.code, filter.search), contains(table.name, filter.search)) : undefined,
      filter.isActive === undefined ? undefined : eq(table.isActive, filter.isActive),
    ]);
    const { page, size, offset } = pageWindow(filter);
    const rows = this.db.select().from(table).where(condition).orderBy(asc(table.code)).limit(size).offset(offset).all();
    const items = rows.map((row) => this.loaded(row.id, () => this.#restore(row)));
    return paged(items, page, size, countRows(this.db, table, condition));
  }
}

export class SqliteBudgetRepository extends Repository<Budget> implements BudgetRepository {
  protected readonly mapping = budgetMapping;

  get(id: number): Budget | undefined {
    return this.#select(eq(budgets.id, id))[0];
  }

  byIds(ids: readonly number[]): Budget[] {
    return ids.length === 0 ? [] : this.#select(inArray(budgets.id, [...ids]));
  }

  exists(departmentId: number, categoryId: number, financialYear: number): boolean {
    const condition = and(eq(budgets.departmentId, departmentId), eq(budgets.categoryId, categoryId), eq(budgets.financialYear, financialYear));
    return countRows(this.db, budgets, condition) > 0;
  }

  list(filter: BudgetFilter): Paged<Budget> {
    const condition = where([
      filter.financialYear === undefined ? undefined : eq(budgets.financialYear, filter.financialYear),
      filter.departmentId === undefined ? undefined : eq(budgets.departmentId, filter.departmentId),
      filter.categoryId === undefined ? undefined : eq(budgets.categoryId, filter.categoryId),
      filter.thresholdReached === undefined ? undefined : eq(budgets.thresholdReached, filter.thresholdReached),
    ]);
    const { page, size, offset } = pageWindow(filter);
    const rows = this.db
      .select({ budget: budgets })
      .from(budgets)
      .innerJoin(departments, eq(departments.id, budgets.departmentId))
      .innerJoin(categories, eq(categories.id, budgets.categoryId))
      .where(condition)
      .orderBy(desc(budgets.financialYear), asc(departments.code), asc(categories.code))
      .limit(size)
      .offset(offset)
      .all();
    const items = rows.map(({ budget }) => this.loaded(budget.id, () => restoreBudget(budget)));
    return paged(items, page, size, countRows(this.db, budgets, condition));
  }

  ofYear(financialYear: number, departmentId?: number): Budget[] {
    return this.#select(
      where([eq(budgets.financialYear, financialYear), departmentId === undefined ? undefined : eq(budgets.departmentId, departmentId)]),
    );
  }

  forCategories(departmentId: number, financialYear: number, categoryIds: readonly number[]): Budget[] {
    if (categoryIds.length === 0) {
      return [];
    }
    return this.#select(
      and(eq(budgets.departmentId, departmentId), eq(budgets.financialYear, financialYear), inArray(budgets.categoryId, [...categoryIds])),
    );
  }

  movements(budgetId: number, filter: MovementFilter): Paged<BudgetMovement> {
    const condition = where([
      eq(budgetMovements.budgetId, budgetId),
      filter.kind === undefined ? undefined : eq(budgetMovements.kind, filter.kind),
      filter.requisitionId === undefined ? undefined : eq(budgetMovements.requisitionId, filter.requisitionId),
    ]);
    const { page, size, offset } = pageWindow(filter);
    const rows = this.db.select().from(budgetMovements).where(condition).orderBy(asc(budgetMovements.id)).limit(size).offset(offset).all();
    return paged(rows.map(restoreMovement), page, size, countRows(this.db, budgetMovements, condition));
  }

  #select(condition: SQL | undefined): Budget[] {
    const rows = this.db.select().from(budgets).where(condition).orderBy(asc(budgets.id)).all();
    return rows.map((row) => this.loaded(row.id, () => restoreBudget(row)));
  }
}

export class SqliteRequisitionRepository extends Repository<Requisition> implements RequisitionRepository {
  protected readonly mapping = requisitionMapping;

  get(id: number): Requisition | undefined {
    const row = this.db.select().from(requisitions).where(eq(requisitions.id, id)).get();
    return row ? this.#restore([row])[0] : undefined;
  }

  list(filter: RequisitionFilter): Paged<Requisition> {
    const condition = where([
      filter.departmentId === undefined ? undefined : eq(requisitions.departmentId, filter.departmentId),
      filter.status === undefined ? undefined : eq(requisitions.status, filter.status),
      filter.financialYear === undefined ? undefined : eq(requisitions.financialYear, filter.financialYear),
      filter.requestedBy ? equalsIgnoringCase(requisitions.requestedBy, filter.requestedBy) : undefined,
      filter.search ? contains(requisitions.title, filter.search) : undefined,
      filter.createdFrom ? gte(requisitions.createdAt, startOfDay(filter.createdFrom).toISOString()) : undefined,
      filter.createdTo ? lt(requisitions.createdAt, startOfDay(addDays(filter.createdTo, 1)).toISOString()) : undefined,
      filter.minTotal === undefined ? undefined : gte(requisitions.total, filter.minTotal),
      filter.maxTotal === undefined ? undefined : lte(requisitions.total, filter.maxTotal),
    ]);
    const { page, size, offset } = pageWindow(filter);
    const rows = this.db.select().from(requisitions).where(condition).orderBy(desc(requisitions.id)).limit(size).offset(offset).all();
    return paged(this.#restore(rows), page, size, countRows(this.db, requisitions, condition));
  }

  holdingBudgetCount(departmentId: number): number {
    return countRows(this.db, requisitions, and(eq(requisitions.departmentId, departmentId), inArray(requisitions.status, ["Submitted", "Approved"])));
  }

  #restore(rows: readonly RequisitionRow[]): Requisition[] {
    if (rows.length === 0) {
      return [];
    }
    const ids = rows.map((r) => r.id);
    const lines = groupBy(this.db.select().from(requisitionLines).where(inArray(requisitionLines.requisitionId, ids)).all(), (l) => l.requisitionId);
    const reservations = groupBy(
      this.db.select().from(budgetReservations).where(inArray(budgetReservations.requisitionId, ids)).orderBy(asc(budgetReservations.id)).all(),
      (r) => r.requisitionId,
    );
    return rows.map((row) => this.loaded(row.id, () => restoreRequisition(row, lines.get(row.id) ?? [], reservations.get(row.id) ?? [])));
  }
}

export function createRepositories(context: RepositoryContext): Repositories {
  return {
    departments: new SqliteReferenceItemRepository<Department>(context, departments, departmentMapping, restoreDepartment),
    categories: new SqliteReferenceItemRepository<BudgetCategory>(context, categories as unknown as ReferenceTable, categoryMapping, restoreCategory),
    budgets: new SqliteBudgetRepository(context),
    requisitions: new SqliteRequisitionRepository(context),
    audit: new SqliteAuditRepository(context.db),
  };
}
