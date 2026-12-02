import { describe, expect, it } from "vitest";
import { BudgetChecker } from "../../../src/domain/budgets/budget-checker.js";
import { BudgetFigures } from "../../../src/domain/budgets/budget-figures.js";

describe("budget figures", () => {
  it("work out committed and available money", () => {
    const figures = new BudgetFigures(1_000, 250.25, 300.5);
    expect(figures.committed).toBe(550.75);
    expect(figures.available).toBe(449.25);
    expect(figures.percentUsed).toBe(55.1);
  });

  it("count a budget of zero as fully used once anything is committed", () => {
    expect(new BudgetFigures(0, 0, 0).percentUsed).toBe(0);
    expect(new BudgetFigures(0, 0, 10).percentUsed).toBe(100);
  });

  it("can be more than fully used after money is spent", () => {
    expect(new BudgetFigures(100, 0, 150).percentUsed).toBe(150);
    expect(new BudgetFigures(100, 0, 150).available).toBe(-50);
  });

  it.each([
    [1_000, 0, 799.99, 80, false],
    [1_000, 0, 800, 80, true],
    [1_000, 500, 300, 80, true],
    [0.1, 0, 0.08, 80, true],
    [0, 0, 0, 80, false],
    [0, 0.01, 0, 1, true],
  ])("decides whether amount %d with %d reserved and %d spent reached %d%%", (amount, reserved, spent, threshold, reached) => {
    expect(new BudgetFigures(amount, reserved, spent).hasReached(threshold)).toBe(reached);
  });

  it("add up", () => {
    const total = BudgetFigures.sum([new BudgetFigures(100.1, 0.2, 0), new BudgetFigures(200.2, 0.1, 50)]);
    expect([total.amount, total.reserved, total.spent]).toEqual([300.3, 0.3, 50]);
    expect(BudgetFigures.sum([])).toBe(BudgetFigures.zero);
  });
});

describe("budget checker", () => {
  const budgets = [
    { budgetId: 1, categoryId: 10, available: 500 },
    { budgetId: 2, categoryId: 20, available: 100 },
    { budgetId: 3, categoryId: 30, available: -20 },
  ];

  it("adds up the demands per category, in category order", () => {
    const result = BudgetChecker.check(
      [
        { categoryId: 20, amount: 40.1 },
        { categoryId: 10, amount: 200 },
        { categoryId: 20, amount: 59.9 },
      ],
      budgets,
    );
    expect(result.lines.map((l) => [l.categoryId, l.requested, l.budgetId, l.available, l.shortfall, l.isCovered])).toEqual([
      [10, 200, 1, 500, 0, true],
      [20, 100, 2, 100, 0, true],
    ]);
    expect(result.passes).toBe(true);
    expect(result.totalRequested).toBe(300);
    expect(result.totalShortfall).toBe(0);
  });

  it("reports the shortfall of a category that is not covered", () => {
    const result = BudgetChecker.check([{ categoryId: 20, amount: 100.01 }], budgets);
    expect(result.passes).toBe(false);
    expect(result.lines[0]).toMatchObject({ shortfall: 0.01, hasBudget: true, isCovered: false });
  });

  it("treats a category without a budget as short of everything", () => {
    const result = BudgetChecker.check([{ categoryId: 40, amount: 75 }], budgets);
    expect(result.lines[0]).toMatchObject({ budgetId: null, available: 0, shortfall: 75, hasBudget: false, isCovered: false });
    expect(result.totalShortfall).toBe(75);
  });

  it("never offers more than nothing from an overspent budget", () => {
    const result = BudgetChecker.check([{ categoryId: 30, amount: 5 }], budgets);
    expect(result.lines[0]).toMatchObject({ available: 0, shortfall: 5 });
  });

  it("does not pass a check with nothing in it", () => {
    expect(BudgetChecker.check([], budgets).passes).toBe(false);
  });
});
