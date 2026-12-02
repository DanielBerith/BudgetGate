import { Money } from "../common/money.js";
import { round } from "../common/numbers.js";

/** The amount allocated, the money reserved by open requisitions and the money spent on orders. */
export class BudgetFigures {
  static readonly zero = new BudgetFigures(0, 0, 0);

  readonly amount: number;
  readonly reserved: number;
  readonly spent: number;

  constructor(amount: number, reserved: number, spent: number) {
    this.amount = amount;
    this.reserved = reserved;
    this.spent = spent;
  }

  static sum(figures: Iterable<BudgetFigures>): BudgetFigures {
    let total = BudgetFigures.zero;
    for (const next of figures) {
      total = total.plus(next);
    }
    return total;
  }

  get committed(): number {
    return Money.round(this.reserved + this.spent);
  }

  get available(): number {
    return Money.round(this.amount - this.committed);
  }

  /** Committed money as a share of the amount, with one decimal. A budget of zero is 100% used once anything is committed. */
  get percentUsed(): number {
    if (this.amount === 0) {
      return this.committed > 0 ? 100 : 0;
    }
    return round((this.committed * 100) / this.amount, 1);
  }

  hasReached(thresholdPercent: number): boolean {
    return this.committed > 0 && Money.round(this.committed * 100) >= Money.round(this.amount * thresholdPercent);
  }

  plus(other: BudgetFigures): BudgetFigures {
    return new BudgetFigures(Money.round(this.amount + other.amount), Money.round(this.reserved + other.reserved), Money.round(this.spent + other.spent));
  }
}
