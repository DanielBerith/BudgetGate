import { describe, expect, it } from "vitest";
import { Budget, type BudgetThresholdReached } from "../../../src/domain/budgets/budget.js";
import { budget, DepartmentId, Equipment, Later, Now, ruleError, Year } from "../support/test-data.js";

const figuresOf = (b: Budget) => [b.amount, b.reserved, b.spent, b.available];

describe("a new budget", () => {
  it("starts with its amount available and an allocation in the ledger", () => {
    const created = Budget.create(DepartmentId, Equipment, Year, 5_000, 80, Now);
    expect(figuresOf(created)).toEqual([5_000, 0, 0, 5_000]);
    expect(created.thresholdReached).toBe(false);
    expect(created.movements.map((m) => [m.kind, m.amount, m.requisitionId, m.description])).toEqual([["Allocated", 5_000, null, "Budget allocated"]]);
    expect(created.movements[0]?.after.available).toBe(5_000);
  });

  it("may be zero", () => {
    expect(Budget.create(DepartmentId, Equipment, Year, 0, 80, Now).amount).toBe(0);
  });

  it.each([
    [-1, 80, "Budget amount must be greater than zero."],
    [1.234, 80, "Budget amount can have at most 2 decimals."],
    [1_000_000_000.01, 80, "Budget amount must be at most 1000000000.00."],
    [100, 0, "Warning threshold must be between 1 and 100."],
    [100, 101, "Warning threshold must be between 1 and 100."],
  ])("refuses an amount of %d with a threshold of %d", (amount, threshold, message) => {
    expect(ruleError(() => Budget.create(DepartmentId, Equipment, Year, amount, threshold, Now)).message).toBe(message);
  });
});

describe("reserving, releasing and spending", () => {
  it("holds money for a requisition", () => {
    const b = budget(Equipment, 1_000);
    b.reserve(7, 250.5, Later);
    expect(figuresOf(b)).toEqual([1_000, 250.5, 0, 749.5]);
    const movement = b.movements[1];
    expect(movement).toMatchObject({ kind: "Reserved", amount: 250.5, requisitionId: 7, description: "Reserved for requisition 7", occurredAt: Later });
    expect([movement?.after.reserved, movement?.after.available]).toEqual([250.5, 749.5]);
  });

  it("may reserve exactly what is available, but not a cent more", () => {
    const b = budget(Equipment, 100);
    b.reserve(1, 60, Now);
    const error = ruleError(() => b.reserve(2, 40.01, Now));
    expect([error.code, error.message]).toEqual(["insufficient_budget", "40.01 is needed but only 40.00 is available."]);
    b.reserve(2, 40, Now);
    expect(b.available).toBe(0);
  });

  it("only reserves positive amounts in cents", () => {
    const b = budget(Equipment, 100);
    expect(ruleError(() => b.reserve(1, 0, Now)).message).toBe("Reserved amount must be greater than zero.");
    expect(ruleError(() => b.reserve(1, 0.001, Now)).message).toBe("Reserved amount can have at most 2 decimals.");
  });

  it("gives back released money", () => {
    const b = budget(Equipment, 1_000);
    b.reserve(3, 400, Now);
    b.release(3, 400, "cancelled", Later);
    expect(figuresOf(b)).toEqual([1_000, 0, 0, 1_000]);
    expect(b.movements.at(-1)).toMatchObject({ kind: "Released", amount: 400, description: "Released: requisition 3 cancelled" });
  });

  it("turns reserved money into spend", () => {
    const b = budget(Equipment, 1_000);
    b.reserve(4, 300.3, Now);
    b.spend(4, 300.3, Later);
    expect(figuresOf(b)).toEqual([1_000, 0, 300.3, 699.7]);
    expect(b.movements.at(-1)).toMatchObject({ kind: "Spent", description: "Spent on the order for requisition 4" });
  });

  it("cannot release or spend more than is reserved", () => {
    const b = budget(Equipment, 1_000);
    b.reserve(5, 100, Now);
    expect(() => b.release(5, 100.01, "rejected", Now)).toThrow("Cannot release 100.01; only 100.00 is reserved.");
    expect(() => b.spend(5, 200, Now)).toThrow("Cannot spend 200.00; only 100.00 is reserved.");
  });

  it("keeps the figures exact over many small reservations", () => {
    const b = budget(Equipment, 1);
    for (let i = 0; i < 10; i++) {
      b.reserve(i, 0.1, Now);
    }
    expect(b.reserved).toBe(1);
    expect(b.available).toBe(0);
  });
});

describe("revising a budget", () => {
  it("changes the amount and threshold and records the difference", () => {
    const b = budget(Equipment, 1_000);
    b.revise(1_250.5, 90, Year, Later);
    expect([b.amount, b.warningThresholdPercent]).toEqual([1_250.5, 90]);
    expect(b.movements.at(-1)).toMatchObject({ kind: "Revised", amount: 250.5, description: "Budget increased" });
    b.revise(1_000, 90, Year, Later);
    expect(b.movements.at(-1)).toMatchObject({ kind: "Revised", amount: -250.5, description: "Budget reduced" });
  });

  it("records nothing when only the threshold changes", () => {
    const b = budget(Equipment, 1_000);
    b.revise(1_000, 50, Year, Now);
    expect(b.movements).toHaveLength(1);
    expect(b.warningThresholdPercent).toBe(50);
  });

  it("can go down to the committed money but not below it", () => {
    const b = budget(Equipment, 1_000);
    b.reserve(1, 300, Now);
    b.reserve(2, 200, Now);
    b.spend(2, 200, Now);
    const error = ruleError(() => b.revise(499.99, 80, Year, Now));
    expect([error.code, error.message]).toEqual(["budget_below_committed", "The budget cannot be set to 499.99; 500.00 is already reserved or spent."]);
    b.revise(500, 80, Year, Now);
    expect(b.available).toBe(0);
  });

  it("is allowed for next year's budget but not once the year has ended", () => {
    const next = budget(Equipment, 1_000, { year: Year + 1 });
    next.revise(2_000, 80, Year, Now);
    expect(next.amount).toBe(2_000);
    const error = ruleError(() => budget(Equipment, 1_000).revise(2_000, 80, Year + 1, Now));
    expect([error.code, error.message]).toEqual(["financial_year_ended", "Financial year 2026 has ended; its budgets can no longer be changed."]);
  });

  it("checks the new amount and threshold", () => {
    const b = budget(Equipment, 1_000);
    expect(ruleError(() => b.revise(-5, 80, Year, Now)).code).toBe("invalid_amount");
    expect(ruleError(() => b.revise(500, 120, Year, Now)).code).toBe("invalid_percentage");
    expect(b.amount).toBe(1_000);
  });
});

describe("the warning threshold", () => {
  const thresholdEvents = (b: Budget) => b.dequeueEvents().filter((e): e is BudgetThresholdReached => e.type === "BudgetThresholdReached");

  it("raises an event when committed money reaches it", () => {
    const b = budget(Equipment, 1_000);
    b.reserve(1, 799.99, Now);
    expect(b.thresholdReached).toBe(false);
    expect(b.hasEvents).toBe(false);
    b.reserve(2, 0.01, Later);
    expect(b.thresholdReached).toBe(true);
    expect(thresholdEvents(b)).toEqual([
      {
        type: "BudgetThresholdReached",
        budgetId: b.id,
        departmentId: DepartmentId,
        categoryId: Equipment,
        financialYear: Year,
        amount: 1_000,
        committed: 800,
        percentUsed: 80,
        thresholdPercent: 80,
        occurredAt: Later,
      },
    ]);
  });

  it("raises it once, and again only after use falls below the threshold", () => {
    const b = budget(Equipment, 100, { threshold: 50 });
    b.reserve(1, 50, Now);
    b.reserve(2, 10, Now);
    expect(thresholdEvents(b)).toHaveLength(1);
    b.release(2, 10, "rejected", Now);
    expect(b.thresholdReached).toBe(true);
    b.release(1, 50, "cancelled", Now);
    expect(b.thresholdReached).toBe(false);
    b.reserve(3, 70, Now);
    expect(thresholdEvents(b).map((e) => e.committed)).toEqual([70]);
  });

  it("is checked again when the budget is revised", () => {
    const b = budget(Equipment, 1_000);
    b.reserve(1, 600, Now);
    b.revise(700, 80, Year, Now);
    expect(thresholdEvents(b)).toHaveLength(1);
    b.revise(2_000, 80, Year, Now);
    expect(b.thresholdReached).toBe(false);
    b.revise(2_000, 30, Year, Now);
    expect(thresholdEvents(b).map((e) => e.thresholdPercent)).toEqual([30]);
  });

  it("is not raised again when reserved money is spent", () => {
    const b = budget(Equipment, 100);
    b.reserve(1, 90, Now);
    b.clearEvents();
    b.spend(1, 90, Now);
    expect(b.hasEvents).toBe(false);
    expect(b.thresholdReached).toBe(true);
  });

  it("is not raised for a budget of zero with nothing committed", () => {
    const b = budget(Equipment, 0);
    b.revise(0, 1, Year, Now);
    expect(b.thresholdReached).toBe(false);
    expect(b.hasEvents).toBe(false);
  });
});

describe("a restored budget", () => {
  it("keeps its figures but starts with no movements in memory", () => {
    const b = Budget.restore({
      id: 3,
      version: 4,
      departmentId: DepartmentId,
      categoryId: Equipment,
      financialYear: Year,
      amount: 500,
      reserved: 100,
      spent: 50,
      warningThresholdPercent: 80,
      thresholdReached: false,
      createdAt: Now,
    });
    expect([b.id, b.version, b.available, b.movements.length]).toEqual([3, 4, 350, 0]);
    b.reserve(9, 50, Now);
    expect(b.movements.map((m) => m.kind)).toEqual(["Reserved"]);
  });
});
