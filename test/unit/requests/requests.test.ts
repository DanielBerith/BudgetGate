import { describe, expect, it } from "vitest";
import { budgetQuery, budgetStatusQuery, createBudgetRequest, movementQuery, reviseBudgetRequest } from "../../../src/application/budgets/budget-contracts.js";
import { RequestValidationError } from "../../../src/application/common/errors.js";
import { parse } from "../../../src/application/common/validation.js";
import { createReferenceItemRequest, referenceItemQuery } from "../../../src/application/reference/reference-service.js";
import {
  approveRequest,
  createRequisitionRequest,
  lineRequest,
  reasonRequest,
  requisitionQuery,
  updateRequisitionRequest,
} from "../../../src/application/requisitions/requisition-contracts.js";

function errorsOf(act: () => unknown): Record<string, string[]> {
  try {
    act();
  } catch (error) {
    expect(error).toBeInstanceOf(RequestValidationError);
    return (error as RequestValidationError).errors;
  }
  return {};
}

const createBudget = createBudgetRequest(2026);
const createRequisition = createRequisitionRequest(2026, "2026-06-15");

describe("reference item requests", () => {
  it("need a code of letters, digits and dashes and a name", () => {
    expect(parse(createReferenceItemRequest, { code: " it-1 ", name: " IT " })).toEqual({ code: "it-1", name: "IT" });
    expect(errorsOf(() => parse(createReferenceItemRequest, { code: "a.b", name: 5 }))).toEqual({
      code: ["Can only contain letters, digits and dashes."],
      name: ["Must be text."],
    });
  });

  it("filter by search text and active flag", () => {
    expect(parse(referenceItemQuery, { search: " op ", isActive: "TRUE", page: "2" })).toEqual({ search: "op", isActive: true, page: 2 });
    expect(errorsOf(() => parse(referenceItemQuery, { search: "x".repeat(101), page: "0" }))).toEqual({
      search: ["Must be at most 100 characters."],
      page: ["Must be between 1 and 100000."],
    });
  });
});

describe("budget requests", () => {
  it("accept a budget for this year or the next, with an optional threshold", () => {
    expect(parse(createBudget, { departmentId: 1, categoryId: 2, financialYear: 2027, amount: 0 })).toEqual({
      departmentId: 1,
      categoryId: 2,
      financialYear: 2027,
      amount: 0,
    });
    expect(parse(createBudget, { departmentId: 1, categoryId: 2, financialYear: 2026, amount: 10.5, warningThresholdPercent: 95 }).warningThresholdPercent).toBe(95);
  });

  it("report every invalid field", () => {
    expect(errorsOf(() => parse(createBudget, { departmentId: 1.5, financialYear: 2025, amount: "100", warningThresholdPercent: 50.5 }))).toEqual({
      departmentId: ["Must be a whole number."],
      categoryId: ["Required."],
      financialYear: ["Must be between 2026 and 2027."],
      amount: ["Must be a number."],
      warningThresholdPercent: ["Must be a whole number."],
    });
  });

  it("revise with an amount in cents", () => {
    expect(parse(reviseBudgetRequest, { amount: 99.99 })).toEqual({ amount: 99.99 });
    expect(errorsOf(() => parse(reviseBudgetRequest, { amount: 0.001, warningThresholdPercent: 0 }))).toEqual({
      amount: ["Can have at most 2 decimals."],
      warningThresholdPercent: ["Must be between 1 and 100."],
    });
  });

  it("filter lists, movements and the status report", () => {
    expect(parse(budgetQuery, { financialYear: "2026", thresholdReached: "false", categoryId: "3" })).toEqual({
      financialYear: 2026,
      thresholdReached: false,
      categoryId: 3,
    });
    expect(parse(movementQuery, { kind: "spent", requisitionId: "7" })).toEqual({ kind: "Spent", requisitionId: 7 });
    expect(parse(budgetStatusQuery, {})).toEqual({});
    expect(errorsOf(() => parse(budgetStatusQuery, { financialYear: "2101", departmentId: "0" }))).toEqual({
      financialYear: ["Must be between 2000 and 2100."],
      departmentId: ["Must be a positive number."],
    });
  });
});

describe("requisition requests", () => {
  it("default the year and the optional fields", () => {
    expect(parse(createRequisition, { departmentId: 3, title: " Chairs " })).toEqual({
      departmentId: 3,
      title: "Chairs",
      justification: null,
      neededBy: null,
    });
  });

  it("accept a needed-by date from today on", () => {
    expect(parse(createRequisition, { departmentId: 3, title: "Chairs", neededBy: "2026-06-15" }).neededBy).toBe("2026-06-15");
    expect(errorsOf(() => parse(createRequisition, { departmentId: 3, title: "Chairs", neededBy: "2026-06-14" }))).toEqual({
      neededBy: ["Must be on or after 2026-06-15."],
    });
    expect(errorsOf(() => parse(updateRequisitionRequest("2026-06-15"), { title: "Chairs", neededBy: "2101-01-01" }))).toEqual({
      neededBy: ["Must be between 2000-01-01 and 2100-12-31."],
    });
  });

  it("report line errors by position", () => {
    const errors = errorsOf(() =>
      parse(createRequisition, {
        departmentId: 3,
        title: "Chairs",
        lines: [{ categoryId: 1, description: "Chair", quantity: 1, unitPrice: 1 }, "not a line", { categoryId: 1 }],
      }),
    );
    expect(errors).toEqual({
      "lines[1]": ["Must be an object."],
      "lines[2].description": ["Required."],
      "lines[2].quantity": ["Required."],
      "lines[2].unitPrice": ["Required."],
    });
    expect(errorsOf(() => parse(createRequisition, { departmentId: 3, title: "Chairs", lines: {} }))).toEqual({ lines: ["Must be a list."] });
  });

  it("accept quantities and prices in cents up to their limits", () => {
    expect(parse(lineRequest, { categoryId: 1, description: "Item", quantity: 1_000_000, unitPrice: 100_000_000 })).toMatchObject({ quantity: 1_000_000 });
    expect(errorsOf(() => parse(lineRequest, { categoryId: 1, description: "x".repeat(201), quantity: -2, unitPrice: 0 }))).toEqual({
      description: ["Must be at most 200 characters."],
      quantity: ["Must be greater than 0."],
      unitPrice: ["Must be greater than 0."],
    });
  });

  it("take an optional comment to approve and a required reason to reject or cancel", () => {
    expect(parse(approveRequest, undefined)).toEqual({ comment: null });
    expect(parse(reasonRequest, { reason: " Too late " })).toEqual({ reason: "Too late" });
    expect(errorsOf(() => parse(reasonRequest, {}))).toEqual({ reason: ["Required."] });
    expect(errorsOf(() => parse(approveRequest, { comment: 12 }))).toEqual({ comment: ["Must be text."] });
  });

  it("filter the list and check the ranges", () => {
    expect(parse(requisitionQuery, { status: "submitted", minTotal: "10.5", createdFrom: "2026-06-01", requestedBy: " requester1 " })).toEqual({
      status: "Submitted",
      minTotal: 10.5,
      createdFrom: "2026-06-01",
      requestedBy: "requester1",
    });
    expect(errorsOf(() => parse(requisitionQuery, { minTotal: "5", maxTotal: "4.99", createdFrom: "2026-06-02", createdTo: "2026-06-01" }))).toEqual({
      maxTotal: ["Must be at least minTotal."],
      createdTo: ["Must be on or after createdFrom."],
    });
    expect(errorsOf(() => parse(requisitionQuery, { maxTotal: "1000000000000.01", departmentId: "x" }))).toEqual({
      maxTotal: ["Must be at most 1000000000000."],
      departmentId: ["Must be a number."],
    });
  });
});
