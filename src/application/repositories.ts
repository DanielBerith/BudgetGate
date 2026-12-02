import type { Budget, BudgetMovement, BudgetMovementKind } from "../domain/budgets/budget.js";
import type { DateOnly } from "../domain/common/dates.js";
import { NotFoundError } from "../domain/common/errors.js";
import type { BudgetCategory, Department, ReferenceItem } from "../domain/reference/reference-item.js";
import type { Requisition, RequisitionStatus } from "../domain/requisitions/requisition.js";
import type { AuditRepositories } from "./audit/audit-service.js";
import type { PageRequest, Paged } from "./common/paging.js";
import type { UnitOfWork } from "./common/ports.js";

export interface ReferenceItemFilter extends PageRequest {
  search?: string | undefined;
  isActive?: boolean | undefined;
}

export interface ReferenceItemRepository<T extends ReferenceItem> {
  get(id: number): T | undefined;
  byIds(ids: Iterable<number>): Map<number, T>;
  codeTaken(code: string): boolean;
  list(filter: ReferenceItemFilter): Paged<T>;
  add(item: T): T;
}

export interface BudgetFilter extends PageRequest {
  financialYear?: number | undefined;
  departmentId?: number | undefined;
  categoryId?: number | undefined;
  thresholdReached?: boolean | undefined;
}

export interface MovementFilter extends PageRequest {
  kind?: BudgetMovementKind | undefined;
  requisitionId?: number | undefined;
}

export interface BudgetRepository {
  get(id: number): Budget | undefined;
  byIds(ids: readonly number[]): Budget[];
  exists(departmentId: number, categoryId: number, financialYear: number): boolean;
  /** Latest year first, then by department and category code. */
  list(filter: BudgetFilter): Paged<Budget>;
  ofYear(financialYear: number, departmentId?: number): Budget[];
  forCategories(departmentId: number, financialYear: number, categoryIds: readonly number[]): Budget[];
  movements(budgetId: number, filter: MovementFilter): Paged<BudgetMovement>;
  add(budget: Budget): Budget;
}

export interface RequisitionFilter extends PageRequest {
  departmentId?: number | undefined;
  status?: RequisitionStatus | undefined;
  financialYear?: number | undefined;
  requestedBy?: string | undefined;
  search?: string | undefined;
  createdFrom?: DateOnly | undefined;
  createdTo?: DateOnly | undefined;
  minTotal?: number | undefined;
  maxTotal?: number | undefined;
}

export interface RequisitionRepository {
  get(id: number): Requisition | undefined;
  list(filter: RequisitionFilter): Paged<Requisition>;
  /** Submitted and approved requisitions of the department, which hold reserved money. */
  holdingBudgetCount(departmentId: number): number;
  add(requisition: Requisition): Requisition;
}

export interface Repositories extends AuditRepositories {
  departments: ReferenceItemRepository<Department>;
  categories: ReferenceItemRepository<BudgetCategory>;
  budgets: BudgetRepository;
  requisitions: RequisitionRepository;
}

export type AppUnitOfWork = UnitOfWork<Repositories>;

export function found<T>(value: T | undefined, entityName: string, id: number): T {
  if (value === undefined) {
    throw new NotFoundError(entityName, id);
  }
  return value;
}
