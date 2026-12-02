import { z } from "zod";
import type { BudgetCheckResult } from "../../domain/budgets/budget-checker.js";
import type { DateOnly } from "../../domain/common/dates.js";
import { Money } from "../../domain/common/money.js";
import type { BudgetCategory } from "../../domain/reference/reference-item.js";
import { Requisition, RequisitionLine, RequisitionStatuses, type RequisitionStatus } from "../../domain/requisitions/requisition.js";
import { EarliestYear, LatestYear } from "../budgets/budget-contracts.js";
import {
  checkDateRange,
  date,
  dateProblem,
  id,
  integer,
  list,
  number,
  object,
  optionalText,
  pagingShape,
  query,
  text,
  type NumberRule,
} from "../common/validation.js";

const MaxTotalFilter = 1_000_000_000_000;

export const lineRequest = object({
  categoryId: id(),
  description: text(RequisitionLine.DescriptionMaxLength),
  quantity: number({ min: 0, max: RequisitionLine.MaxQuantity, decimals: Money.decimals }),
  unitPrice: number({ min: 0, max: RequisitionLine.MaxUnitPrice, decimals: Money.decimals }),
});

export type LineRequest = z.output<typeof lineRequest>;

function neededBy(today: DateOnly) {
  return date()
    .superRefine((value, ctx) => {
      if (dateProblem(value) === undefined && value < today) {
        ctx.addIssue({ code: "custom", message: `Must be on or after ${today}.` });
      }
    })
    .nullish()
    .transform((value) => value ?? null);
}

function details(today: DateOnly) {
  return {
    title: text(Requisition.TitleMaxLength),
    justification: optionalText(Requisition.JustificationMaxLength),
    neededBy: neededBy(today),
  };
}

export function createRequisitionRequest(currentYear: number, today: DateOnly) {
  return object({
    departmentId: id(),
    financialYear: integer(currentYear, currentYear + 1).optional(),
    ...details(today),
    lines: list(lineRequest, { max: Requisition.MaxLines }).optional(),
  });
}

export function updateRequisitionRequest(today: DateOnly) {
  return object(details(today));
}

export const approveRequest = object({ comment: optionalText(Requisition.ReasonMaxLength) });

export const reasonRequest = object({ reason: text(Requisition.ReasonMaxLength) });

const totalRule: NumberRule = { min: 0, minInclusive: true, max: MaxTotalFilter, decimals: Money.decimals };

export const requisitionQuery = z
  .object({
    departmentId: query.id(),
    status: query.oneOf(RequisitionStatuses),
    financialYear: query.integer(EarliestYear, LatestYear),
    requestedBy: query.text(Requisition.ActorMaxLength),
    search: query.text(100),
    createdFrom: query.date(),
    createdTo: query.date(),
    minTotal: query.number(totalRule),
    maxTotal: query.number(totalRule),
    ...pagingShape,
  })
  .superRefine((value, ctx) => {
    checkDateRange(value.createdFrom, value.createdTo, ctx, "createdTo", "createdFrom");
    if (value.minTotal !== undefined && value.maxTotal !== undefined && value.maxTotal < value.minTotal) {
      ctx.addIssue({ code: "custom", message: "Must be at least minTotal.", path: ["maxTotal"] });
    }
  });

export interface RequisitionLineDto {
  lineNumber: number;
  categoryId: number;
  categoryCode: string;
  description: string;
  quantity: number;
  unitPrice: number;
  amount: number;
}

export interface ReservationDto {
  budgetId: number;
  categoryId: number;
  categoryCode: string;
  amount: number;
}

export interface RequisitionDto {
  id: number;
  departmentId: number;
  departmentCode: string;
  financialYear: number;
  financialYearLabel: string;
  title: string;
  justification: string | null;
  neededBy: DateOnly | null;
  status: RequisitionStatus;
  allowedTransitions: RequisitionStatus[];
  total: number;
  lines: RequisitionLineDto[];
  reservations: ReservationDto[];
  requestedBy: string;
  createdAt: Date;
  submittedBy: string | null;
  submittedAt: Date | null;
  approvedBy: string | null;
  approvedAt: Date | null;
  approvalComment: string | null;
  rejectedBy: string | null;
  rejectedAt: Date | null;
  rejectionReason: string | null;
  cancelledBy: string | null;
  cancelledAt: Date | null;
  cancellationReason: string | null;
  orderNumber: string | null;
  orderedBy: string | null;
  orderedAt: Date | null;
}

export function toRequisitionDto(
  requisition: Requisition,
  departmentCode: string,
  yearLabel: string,
  categories: ReadonlyMap<number, BudgetCategory>,
): RequisitionDto {
  const codeOf = (categoryId: number) => categories.get(categoryId)?.code ?? "";
  return {
    id: requisition.id,
    departmentId: requisition.departmentId,
    departmentCode,
    financialYear: requisition.financialYear,
    financialYearLabel: yearLabel,
    title: requisition.title,
    justification: requisition.justification,
    neededBy: requisition.neededBy,
    status: requisition.status,
    allowedTransitions: requisition.allowedTransitions,
    total: requisition.total,
    lines: requisition.lines.map((l) => ({
      lineNumber: l.lineNumber,
      categoryId: l.categoryId,
      categoryCode: codeOf(l.categoryId),
      description: l.description,
      quantity: l.quantity,
      unitPrice: l.unitPrice,
      amount: l.amount,
    })),
    reservations: requisition.reservations.map((r) => ({
      budgetId: r.budgetId,
      categoryId: r.categoryId,
      categoryCode: codeOf(r.categoryId),
      amount: r.amount,
    })),
    requestedBy: requisition.requestedBy,
    createdAt: requisition.createdAt,
    submittedBy: requisition.submittedBy,
    submittedAt: requisition.submittedAt,
    approvedBy: requisition.approvedBy,
    approvedAt: requisition.approvedAt,
    approvalComment: requisition.approvalComment,
    rejectedBy: requisition.rejectedBy,
    rejectedAt: requisition.rejectedAt,
    rejectionReason: requisition.rejectionReason,
    cancelledBy: requisition.cancelledBy,
    cancelledAt: requisition.cancelledAt,
    cancellationReason: requisition.cancellationReason,
    orderNumber: requisition.orderNumber,
    orderedBy: requisition.orderedBy,
    orderedAt: requisition.orderedAt,
  };
}

export interface RequisitionSummaryDto {
  id: number;
  departmentId: number;
  departmentCode: string;
  financialYear: number;
  title: string;
  status: RequisitionStatus;
  total: number;
  lineCount: number;
  requestedBy: string;
  createdAt: Date;
  submittedAt: Date | null;
  orderNumber: string | null;
}

export function toRequisitionSummary(requisition: Requisition, departmentCode: string): RequisitionSummaryDto {
  return {
    id: requisition.id,
    departmentId: requisition.departmentId,
    departmentCode,
    financialYear: requisition.financialYear,
    title: requisition.title,
    status: requisition.status,
    total: requisition.total,
    lineCount: requisition.lines.length,
    requestedBy: requisition.requestedBy,
    createdAt: requisition.createdAt,
    submittedAt: requisition.submittedAt,
    orderNumber: requisition.orderNumber,
  };
}

export interface BudgetCheckLineDto {
  categoryId: number;
  categoryCode: string;
  categoryName: string;
  requested: number;
  budgetId: number | null;
  available: number;
  shortfall: number;
  hasBudget: boolean;
  isCovered: boolean;
}

export interface BudgetCheckDto {
  requisitionId: number;
  financialYear: number;
  financialYearLabel: string;
  passes: boolean;
  totalRequested: number;
  totalShortfall: number;
  lines: BudgetCheckLineDto[];
}

export function toBudgetCheckDto(
  requisition: Requisition,
  check: BudgetCheckResult,
  yearLabel: string,
  categories: ReadonlyMap<number, BudgetCategory>,
): BudgetCheckDto {
  return {
    requisitionId: requisition.id,
    financialYear: requisition.financialYear,
    financialYearLabel: yearLabel,
    passes: check.passes,
    totalRequested: check.totalRequested,
    totalShortfall: check.totalShortfall,
    lines: check.lines.map((l) => ({
      categoryId: l.categoryId,
      categoryCode: categories.get(l.categoryId)?.code ?? "",
      categoryName: categories.get(l.categoryId)?.name ?? "",
      requested: l.requested,
      budgetId: l.budgetId,
      available: l.available,
      shortfall: l.shortfall,
      hasBudget: l.hasBudget,
      isCovered: l.isCovered,
    })),
  };
}

export function describeFailure(check: BudgetCheckDto): string {
  const problems = check.lines
    .filter((l) => !l.isCovered)
    .map((l) =>
      l.hasBudget
        ? `${l.categoryCode} needs ${Money.format(l.requested)} but only ${Money.format(l.available)} is available`
        : `${l.categoryCode} has no budget for ${check.financialYearLabel}`,
    );
  return `The budget check failed: ${problems.join("; ")}.`;
}
