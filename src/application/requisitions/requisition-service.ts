import type { FinancialYearCalendar } from "../../domain/budgets/financial-year-calendar.js";
import { dateOf, type DateOnly } from "../../domain/common/dates.js";
import { BusinessRuleError } from "../../domain/common/errors.js";
import { Requisition, type RequisitionLineDetails } from "../../domain/requisitions/requisition.js";
import type { Budget } from "../../domain/budgets/budget.js";
import { mapPage, type Paged } from "../common/paging.js";
import type { Clock, Transaction } from "../common/ports.js";
import { parse } from "../common/validation.js";
import { CategoryEntity, DepartmentEntity, requireActive } from "../reference/reference-service.js";
import { found, type AppUnitOfWork, type Repositories } from "../repositories.js";
import {
  approveRequest,
  createRequisitionRequest,
  describeFailure,
  lineRequest,
  reasonRequest,
  requisitionQuery,
  toBudgetCheckDto,
  toRequisitionDto,
  toRequisitionSummary,
  updateRequisitionRequest,
  type BudgetCheckDto,
  type LineRequest,
  type RequisitionDto,
  type RequisitionSummaryDto,
} from "./requisition-contracts.js";

export const RequisitionEntity = "Requisition";

type Tx = Transaction<Repositories>;

export class RequisitionService {
  readonly #uow: AppUnitOfWork;
  readonly #clock: Clock;
  readonly #calendar: FinancialYearCalendar;

  constructor(uow: AppUnitOfWork, clock: Clock, calendar: FinancialYearCalendar) {
    this.#uow = uow;
    this.#clock = clock;
    this.#calendar = calendar;
  }

  list(input: unknown): Paged<RequisitionSummaryDto> {
    const filter = parse(requisitionQuery, input);
    return this.#uow.read((tx) => {
      const page = tx.requisitions.list(filter);
      const departments = tx.departments.byIds(page.items.map((r) => r.departmentId));
      return mapPage(page, (r) => toRequisitionSummary(r, departments.get(r.departmentId)?.code ?? ""));
    });
  }

  get(id: number): RequisitionDto {
    return this.#uow.read((tx) => this.#toDto(tx, load(tx, id)));
  }

  create(actor: string, input: unknown): Promise<RequisitionDto> {
    const today = this.#today();
    const request = parse(createRequisitionRequest(this.#calendar.yearOf(today), today), input);
    return this.#uow.write(actor, (tx) => {
      const department = requireActive(tx.departments, DepartmentEntity, request.departmentId);
      const year = request.financialYear ?? this.#calendar.yearOf(dateOf(tx.now));
      const requisition = Requisition.create(department.id, year, request.title, request.justification, request.neededBy, tx.actor, tx.now);
      for (const line of request.lines ?? []) {
        requisition.addLine(lineDetails(tx, line));
      }
      tx.requisitions.add(requisition);
      tx.save();
      return this.#toDto(tx, requisition);
    });
  }

  update(actor: string, id: number, input: unknown): Promise<RequisitionDto> {
    const request = parse(updateRequisitionRequest(this.#today()), input);
    return this.#change(actor, id, (_, requisition) => requisition.updateDetails(request.title, request.justification, request.neededBy));
  }

  addLine(actor: string, id: number, input: unknown): Promise<RequisitionDto> {
    const request = parse(lineRequest, input);
    return this.#change(actor, id, (tx, requisition) => requisition.addLine(lineDetails(tx, request)));
  }

  updateLine(actor: string, id: number, lineNumber: number, input: unknown): Promise<RequisitionDto> {
    const request = parse(lineRequest, input);
    return this.#change(actor, id, (tx, requisition) => requisition.updateLine(lineNumber, lineDetails(tx, request)));
  }

  removeLine(actor: string, id: number, lineNumber: number): Promise<RequisitionDto> {
    return this.#change(actor, id, (_, requisition) => requisition.removeLine(lineNumber));
  }

  checkBudget(id: number): BudgetCheckDto {
    return this.#uow.read((tx) => {
      const requisition = load(tx, id);
      return this.#checkDto(tx, requisition, budgetsFor(tx, requisition));
    });
  }

  /** Writes take the database lock before reading, so two submissions never reserve the same money. */
  submit(actor: string, id: number): Promise<RequisitionDto> {
    return this.#change(actor, id, (tx, requisition) => {
      Requisition.Transitions.ensureCanTransition(requisition.status, "Submitted");
      requireActive(tx.departments, DepartmentEntity, requisition.departmentId);
      for (const categoryId of requisition.categoryIds) {
        requireActive(tx.categories, CategoryEntity, categoryId);
      }
      const currentYear = this.#calendar.yearOf(dateOf(tx.now));
      const budgets = budgetsFor(tx, requisition);
      const check = this.#checkDto(tx, requisition, budgets);
      if (requisition.lines.length > 0 && requisition.financialYear >= currentYear && !check.passes) {
        throw new BusinessRuleError("budget_check_failed", describeFailure(check), {
          title: "The budgets cannot cover the requisition.",
          extensions: { budgetCheck: check },
        });
      }
      requisition.submit(budgets, currentYear, tx.actor, tx.now);
    });
  }

  approve(actor: string, id: number, input: unknown): Promise<RequisitionDto> {
    const request = parse(approveRequest, input);
    return this.#change(actor, id, (tx, requisition) => requisition.approve(tx.actor, request.comment, tx.now));
  }

  reject(actor: string, id: number, input: unknown): Promise<RequisitionDto> {
    const request = parse(reasonRequest, input);
    return this.#change(actor, id, (tx, requisition) => requisition.reject(tx.actor, request.reason, reservedBudgets(tx, requisition), tx.now));
  }

  cancel(actor: string, id: number, input: unknown): Promise<RequisitionDto> {
    const request = parse(reasonRequest, input);
    return this.#change(actor, id, (tx, requisition) => requisition.cancel(tx.actor, request.reason, reservedBudgets(tx, requisition), tx.now));
  }

  convertToOrder(actor: string, id: number): Promise<RequisitionDto> {
    return this.#change(actor, id, (tx, requisition) => requisition.convertToOrder(tx.actor, reservedBudgets(tx, requisition), tx.now));
  }

  #today(): DateOnly {
    return dateOf(this.#clock.now());
  }

  #change(actor: string, id: number, change: (tx: Tx, requisition: Requisition) => void): Promise<RequisitionDto> {
    return this.#uow.write(actor, (tx) => {
      const requisition = load(tx, id);
      change(tx, requisition);
      tx.save();
      return this.#toDto(tx, requisition);
    });
  }

  #toDto(tx: Repositories, requisition: Requisition): RequisitionDto {
    const department = found(tx.departments.get(requisition.departmentId), DepartmentEntity, requisition.departmentId);
    const categoryIds = [...requisition.lines.map((l) => l.categoryId), ...requisition.reservations.map((r) => r.categoryId)];
    return toRequisitionDto(requisition, department.code, this.#calendar.label(requisition.financialYear), tx.categories.byIds(categoryIds));
  }

  #checkDto(tx: Repositories, requisition: Requisition, budgets: readonly Budget[]): BudgetCheckDto {
    const check = requisition.checkBudget(budgets);
    const categories = tx.categories.byIds(check.lines.map((l) => l.categoryId));
    return toBudgetCheckDto(requisition, check, this.#calendar.label(requisition.financialYear), categories);
  }
}

function load(tx: Repositories, id: number): Requisition {
  return found(tx.requisitions.get(id), RequisitionEntity, id);
}

function lineDetails(tx: Repositories, line: LineRequest): RequisitionLineDetails {
  const category = requireActive(tx.categories, CategoryEntity, line.categoryId);
  return { categoryId: category.id, description: line.description, quantity: line.quantity, unitPrice: line.unitPrice };
}

function budgetsFor(tx: Repositories, requisition: Requisition): Budget[] {
  return tx.budgets.forCategories(requisition.departmentId, requisition.financialYear, requisition.categoryIds);
}

function reservedBudgets(tx: Repositories, requisition: Requisition): Budget[] {
  return tx.budgets.byIds(requisition.reservations.map((r) => r.budgetId));
}
