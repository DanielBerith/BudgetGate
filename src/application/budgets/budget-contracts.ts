import { z } from "zod";
import { Budget, BudgetMovementKinds, type BudgetMovement, type BudgetMovementKind } from "../../domain/budgets/budget.js";
import type { BudgetFigures } from "../../domain/budgets/budget-figures.js";
import type { FinancialYearCalendar } from "../../domain/budgets/financial-year-calendar.js";
import type { DateOnly } from "../../domain/common/dates.js";
import { Money } from "../../domain/common/money.js";
import type { BudgetCategory, Department } from "../../domain/reference/reference-item.js";
import { id, integer, number, object, pagingShape, query, type NumberRule } from "../common/validation.js";

export const EarliestYear = 2000;
export const LatestYear = 2100;

const amountRule: NumberRule = { min: 0, minInclusive: true, max: Budget.MaxAmount, decimals: Money.decimals };
const threshold = () => integer(1, 100).optional();

export function createBudgetRequest(currentYear: number) {
  return object({
    departmentId: id(),
    categoryId: id(),
    financialYear: integer(currentYear, currentYear + 1),
    amount: number(amountRule),
    warningThresholdPercent: threshold(),
  });
}

export const reviseBudgetRequest = object({ amount: number(amountRule), warningThresholdPercent: threshold() });

export const budgetQuery = z.object({
  financialYear: query.integer(EarliestYear, LatestYear),
  departmentId: query.id(),
  categoryId: query.id(),
  thresholdReached: query.boolean(),
  ...pagingShape,
});

export const movementQuery = z.object({ kind: query.oneOf(BudgetMovementKinds), requisitionId: query.id(), ...pagingShape });

export const budgetStatusQuery = z.object({ financialYear: query.integer(EarliestYear, LatestYear), departmentId: query.id() });

export interface BudgetFiguresDto {
  amount: number;
  reserved: number;
  spent: number;
  available: number;
  percentUsed: number;
}

export function toFiguresDto(figures: BudgetFigures): BudgetFiguresDto {
  return {
    amount: figures.amount,
    reserved: figures.reserved,
    spent: figures.spent,
    available: figures.available,
    percentUsed: figures.percentUsed,
  };
}

export interface BudgetDto {
  id: number;
  financialYear: number;
  financialYearLabel: string;
  departmentId: number;
  departmentCode: string;
  departmentName: string;
  categoryId: number;
  categoryCode: string;
  categoryName: string;
  figures: BudgetFiguresDto;
  warningThresholdPercent: number;
  thresholdReached: boolean;
  createdAt: Date;
}

export function toBudgetDto(budget: Budget, department: Department, category: BudgetCategory, calendar: FinancialYearCalendar): BudgetDto {
  return {
    id: budget.id,
    financialYear: budget.financialYear,
    financialYearLabel: calendar.label(budget.financialYear),
    departmentId: department.id,
    departmentCode: department.code,
    departmentName: department.name,
    categoryId: category.id,
    categoryCode: category.code,
    categoryName: category.name,
    figures: toFiguresDto(budget.figures),
    warningThresholdPercent: budget.warningThresholdPercent,
    thresholdReached: budget.thresholdReached,
    createdAt: budget.createdAt,
  };
}

export interface BudgetMovementDto {
  id: number;
  kind: BudgetMovementKind;
  amount: number;
  requisitionId: number | null;
  description: string;
  after: BudgetFiguresDto;
  occurredAt: Date;
}

export function toMovementDto(movement: BudgetMovement): BudgetMovementDto {
  return {
    id: movement.id,
    kind: movement.kind,
    amount: movement.amount,
    requisitionId: movement.requisitionId,
    description: movement.description,
    after: toFiguresDto(movement.after),
    occurredAt: movement.occurredAt,
  };
}

export interface CategoryBudgetStatusDto {
  budgetId: number;
  categoryId: number;
  categoryCode: string;
  categoryName: string;
  figures: BudgetFiguresDto;
  warningThresholdPercent: number;
  thresholdReached: boolean;
}

export interface DepartmentBudgetStatusDto {
  departmentId: number;
  departmentCode: string;
  departmentName: string;
  totals: BudgetFiguresDto;
  categories: CategoryBudgetStatusDto[];
}

export interface BudgetStatusDto {
  financialYear: number;
  label: string;
  startDate: DateOnly;
  endDate: DateOnly;
  yearElapsedPercent: number;
  totals: BudgetFiguresDto;
  departments: DepartmentBudgetStatusDto[];
}
