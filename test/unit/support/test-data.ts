import { expect } from "vitest";
import { Budget } from "../../../src/domain/budgets/budget.js";
import { BusinessRuleError } from "../../../src/domain/common/errors.js";
import { Requisition, type RequisitionLineDetails } from "../../../src/domain/requisitions/requisition.js";

export const Now = new Date("2026-06-15T09:00:00Z");
export const Later = new Date("2026-06-20T14:30:00Z");
export const Year = 2026;
export const DepartmentId = 1;
export const Equipment = 10;
export const Travel = 20;
export const Training = 30;

let nextId = 100;

export function budget(categoryId: number, amount: number, options: { threshold?: number; departmentId?: number; year?: number } = {}): Budget {
  const created = Budget.create(options.departmentId ?? DepartmentId, categoryId, options.year ?? Year, amount, options.threshold ?? 80, Now);
  created.assignId(nextId++);
  return created;
}

export function line(categoryId: number, quantity: number, unitPrice: number, description = "Sample item"): RequisitionLineDetails {
  return { categoryId, description, quantity, unitPrice };
}

export function draft(...lines: RequisitionLineDetails[]): Requisition {
  const requisition = Requisition.create(DepartmentId, Year, "Sample requisition", null, null, "requester1", Now);
  requisition.assignId(nextId++);
  for (const details of lines) {
    requisition.addLine(details);
  }
  return requisition;
}

export function submitted(budgets: Budget[], ...lines: RequisitionLineDetails[]): Requisition {
  const requisition = draft(...lines);
  requisition.submit(budgets, Year, "requester1", Now);
  return requisition;
}

export function approved(budgets: Budget[], ...lines: RequisitionLineDetails[]): Requisition {
  const requisition = submitted(budgets, ...lines);
  requisition.approve("approver1", null, Now);
  return requisition;
}

export function ruleError(act: () => unknown): BusinessRuleError {
  try {
    act();
  } catch (error) {
    expect(error).toBeInstanceOf(BusinessRuleError);
    return error as BusinessRuleError;
  }
  throw new Error("Expected a business rule error.");
}
