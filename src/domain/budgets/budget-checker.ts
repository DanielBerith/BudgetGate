import { Money } from "../common/money.js";

export interface BudgetDemand {
  readonly categoryId: number;
  readonly amount: number;
}

export interface BudgetSnapshot {
  readonly budgetId: number;
  readonly categoryId: number;
  readonly available: number;
}

export class BudgetCheckLine {
  readonly categoryId: number;
  readonly requested: number;
  readonly budgetId: number | null;
  readonly available: number;

  constructor(categoryId: number, requested: number, budgetId: number | null, available: number) {
    this.categoryId = categoryId;
    this.requested = requested;
    this.budgetId = budgetId;
    this.available = available;
  }

  get hasBudget(): boolean {
    return this.budgetId !== null;
  }

  /** The part of the request the budget cannot cover; all of it when there is no budget. */
  get shortfall(): number {
    return Math.max(Money.round(this.requested - this.available), 0);
  }

  get isCovered(): boolean {
    return this.hasBudget && this.shortfall === 0;
  }
}

export class BudgetCheckResult {
  readonly lines: readonly BudgetCheckLine[];

  constructor(lines: readonly BudgetCheckLine[]) {
    this.lines = lines;
  }

  get passes(): boolean {
    return this.lines.length > 0 && this.lines.every((l) => l.isCovered);
  }

  get totalRequested(): number {
    return Money.sum(this.lines, (l) => l.requested);
  }

  get totalShortfall(): number {
    return Money.sum(this.lines, (l) => l.shortfall);
  }
}

export const BudgetChecker = {
  check(demands: Iterable<BudgetDemand>, budgets: Iterable<BudgetSnapshot>): BudgetCheckResult {
    const byCategory = new Map<number, BudgetSnapshot>();
    for (const budget of budgets) {
      byCategory.set(budget.categoryId, budget);
    }
    const requested = new Map<number, number>();
    for (const demand of demands) {
      requested.set(demand.categoryId, Money.round((requested.get(demand.categoryId) ?? 0) + demand.amount));
    }
    const lines = [...requested.entries()]
      .sort(([a], [b]) => a - b)
      .map(([categoryId, amount]) => {
        const budget = byCategory.get(categoryId);
        return budget
          ? new BudgetCheckLine(categoryId, amount, budget.budgetId, Math.max(budget.available, 0))
          : new BudgetCheckLine(categoryId, amount, null, 0);
      });
    return new BudgetCheckResult(lines);
  },
};
