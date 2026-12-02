import { Budget } from "../../domain/budgets/budget.js";
import { BudgetFigures } from "../../domain/budgets/budget-figures.js";
import type { FinancialYearCalendar } from "../../domain/budgets/financial-year-calendar.js";
import { dateOf } from "../../domain/common/dates.js";
import { ConflictError } from "../common/errors.js";
import { mapPage, type Paged } from "../common/paging.js";
import type { Clock } from "../common/ports.js";
import { parse } from "../common/validation.js";
import { CategoryEntity, DepartmentEntity, requireActive } from "../reference/reference-service.js";
import { found, type AppUnitOfWork, type Repositories } from "../repositories.js";
import {
  budgetQuery,
  budgetStatusQuery,
  createBudgetRequest,
  movementQuery,
  reviseBudgetRequest,
  toBudgetDto,
  toFiguresDto,
  toMovementDto,
  type BudgetDto,
  type BudgetMovementDto,
  type BudgetStatusDto,
  type DepartmentBudgetStatusDto,
} from "./budget-contracts.js";

export const BudgetEntity = "Budget";

export class BudgetService {
  readonly #uow: AppUnitOfWork;
  readonly #clock: Clock;
  readonly #calendar: FinancialYearCalendar;

  constructor(uow: AppUnitOfWork, clock: Clock, calendar: FinancialYearCalendar) {
    this.#uow = uow;
    this.#clock = clock;
    this.#calendar = calendar;
  }

  get #currentYear(): number {
    return this.#calendar.yearOf(dateOf(this.#clock.now()));
  }

  list(input: unknown): Paged<BudgetDto> {
    const filter = parse(budgetQuery, input);
    return this.#uow.read((tx) => {
      const page = tx.budgets.list(filter);
      return mapPage(page, this.#dtoMaker(tx, page.items));
    });
  }

  get(id: number): BudgetDto {
    return this.#uow.read((tx) => this.#toDto(tx, found(tx.budgets.get(id), BudgetEntity, id)));
  }

  create(actor: string, input: unknown): Promise<BudgetDto> {
    const request = parse(createBudgetRequest(this.#currentYear), input);
    return this.#uow.write(actor, (tx) => {
      const department = requireActive(tx.departments, DepartmentEntity, request.departmentId);
      const category = requireActive(tx.categories, CategoryEntity, request.categoryId);
      const year = request.financialYear;
      if (tx.budgets.exists(department.id, category.id, year)) {
        throw new ConflictError(`A budget for ${department.code} / ${category.code} in ${this.#calendar.label(year)} already exists.`);
      }
      const budget = tx.budgets.add(
        Budget.create(
          department.id,
          category.id,
          year,
          request.amount,
          request.warningThresholdPercent ?? Budget.DefaultWarningThresholdPercent,
          tx.now,
        ),
      );
      tx.save();
      return toBudgetDto(budget, department, category, this.#calendar);
    });
  }

  revise(actor: string, id: number, input: unknown): Promise<BudgetDto> {
    const request = parse(reviseBudgetRequest, input);
    return this.#uow.write(actor, (tx) => {
      const budget = found(tx.budgets.get(id), BudgetEntity, id);
      const threshold = request.warningThresholdPercent ?? budget.warningThresholdPercent;
      budget.revise(request.amount, threshold, this.#calendar.yearOf(dateOf(tx.now)), tx.now);
      tx.save();
      return this.#toDto(tx, budget);
    });
  }

  movements(id: number, input: unknown): Paged<BudgetMovementDto> {
    const filter = parse(movementQuery, input);
    return this.#uow.read((tx) => {
      found(tx.budgets.get(id), BudgetEntity, id);
      return mapPage(tx.budgets.movements(id, filter), toMovementDto);
    });
  }

  status(input: unknown): BudgetStatusDto {
    const filter = parse(budgetStatusQuery, input);
    return this.#uow.read((tx) => {
      const today = dateOf(tx.now);
      const year = filter.financialYear ?? this.#calendar.yearOf(today);
      const budgets = tx.budgets.ofYear(year, filter.departmentId);
      const departments = tx.departments.byIds(budgets.map((b) => b.departmentId));
      const categories = tx.categories.byIds(budgets.map((b) => b.categoryId));
      const byDepartment = new Map<number, Budget[]>();
      for (const budget of budgets) {
        byDepartment.set(budget.departmentId, [...(byDepartment.get(budget.departmentId) ?? []), budget]);
      }
      const rows: DepartmentBudgetStatusDto[] = [...byDepartment].map(([departmentId, held]) => {
        const department = departments.get(departmentId);
        const lines = held.map((budget) => {
          const category = categories.get(budget.categoryId);
          return {
            budgetId: budget.id,
            categoryId: budget.categoryId,
            categoryCode: category?.code ?? "",
            categoryName: category?.name ?? "",
            figures: toFiguresDto(budget.figures),
            warningThresholdPercent: budget.warningThresholdPercent,
            thresholdReached: budget.thresholdReached,
          };
        });
        return {
          departmentId,
          departmentCode: department?.code ?? "",
          departmentName: department?.name ?? "",
          totals: toFiguresDto(BudgetFigures.sum(held.map((b) => b.figures))),
          categories: lines.sort((a, b) => compareCodes(a.categoryCode, b.categoryCode)),
        };
      });
      const period = this.#calendar.period(year);
      return {
        financialYear: year,
        label: period.label,
        startDate: period.start,
        endDate: period.end,
        yearElapsedPercent: this.#calendar.elapsedPercent(year, today),
        totals: toFiguresDto(BudgetFigures.sum(budgets.map((b) => b.figures))),
        departments: rows.sort((a, b) => compareCodes(a.departmentCode, b.departmentCode)),
      };
    });
  }

  #toDto(tx: Repositories, budget: Budget): BudgetDto {
    return this.#dtoMaker(tx, [budget])(budget);
  }

  #dtoMaker(tx: Repositories, budgets: readonly Budget[]): (budget: Budget) => BudgetDto {
    const departments = tx.departments.byIds(budgets.map((b) => b.departmentId));
    const categories = tx.categories.byIds(budgets.map((b) => b.categoryId));
    return (budget) =>
      toBudgetDto(
        budget,
        found(departments.get(budget.departmentId), DepartmentEntity, budget.departmentId),
        found(categories.get(budget.categoryId), CategoryEntity, budget.categoryId),
        this.#calendar,
      );
  }
}

function compareCodes(a: string, b: string): number {
  return a < b ? -1 : a > b ? 1 : 0;
}
