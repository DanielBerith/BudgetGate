import { AggregateRoot, Entity, type DomainEvent } from "../common/entity.js";
import { BusinessRuleError } from "../common/errors.js";
import { Guard } from "../common/guard.js";
import { Money } from "../common/money.js";
import { BudgetFigures } from "./budget-figures.js";

export const BudgetMovementKinds = ["Allocated", "Revised", "Reserved", "Released", "Spent"] as const;
export type BudgetMovementKind = (typeof BudgetMovementKinds)[number];

/** One change to a budget, with the figures it left behind, so the history explains every balance. */
export class BudgetMovement extends Entity {
  static readonly DescriptionMaxLength = 200;

  readonly kind: BudgetMovementKind;
  /** Always positive, except for a revision that lowered the budget. */
  readonly amount: number;
  readonly requisitionId: number | null;
  readonly description: string;
  readonly after: BudgetFigures;
  readonly occurredAt: Date;

  constructor(
    id: number,
    kind: BudgetMovementKind,
    amount: number,
    requisitionId: number | null,
    description: string,
    after: BudgetFigures,
    occurredAt: Date,
  ) {
    super(id);
    this.kind = kind;
    this.amount = amount;
    this.requisitionId = requisitionId;
    this.description = description;
    this.after = after;
    this.occurredAt = occurredAt;
  }
}

export interface BudgetThresholdReached extends DomainEvent {
  readonly type: "BudgetThresholdReached";
  readonly budgetId: number;
  readonly departmentId: number;
  readonly categoryId: number;
  readonly financialYear: number;
  readonly amount: number;
  readonly committed: number;
  readonly percentUsed: number;
  readonly thresholdPercent: number;
}

export interface BudgetState {
  id: number;
  version: number;
  departmentId: number;
  categoryId: number;
  financialYear: number;
  amount: number;
  reserved: number;
  spent: number;
  warningThresholdPercent: number;
  thresholdReached: boolean;
  createdAt: Date;
}

/**
 * The money one department may commit in one category during one financial year. Submitted requisitions reserve
 * money, rejected or cancelled ones release it, and orders turn it into spend.
 */
export class Budget extends AggregateRoot {
  static readonly MaxAmount = 1_000_000_000;
  static readonly DefaultWarningThresholdPercent = 80;

  readonly departmentId: number;
  readonly categoryId: number;
  readonly financialYear: number;
  readonly createdAt: Date;
  #amount: number;
  #reserved: number;
  #spent: number;
  #warningThresholdPercent: number;
  #thresholdReached: boolean;
  readonly #movements: BudgetMovement[] = [];

  private constructor(state: BudgetState) {
    super(state.id, state.version);
    this.departmentId = state.departmentId;
    this.categoryId = state.categoryId;
    this.financialYear = state.financialYear;
    this.createdAt = state.createdAt;
    this.#amount = state.amount;
    this.#reserved = state.reserved;
    this.#spent = state.spent;
    this.#warningThresholdPercent = state.warningThresholdPercent;
    this.#thresholdReached = state.thresholdReached;
  }

  static create(departmentId: number, categoryId: number, financialYear: number, amount: number, warningThresholdPercent: number, now: Date): Budget {
    const budget = new Budget({
      id: 0,
      version: 0,
      departmentId,
      categoryId,
      financialYear,
      amount: checkAmount(amount),
      reserved: 0,
      spent: 0,
      warningThresholdPercent: Guard.percentage(warningThresholdPercent, "Warning threshold"),
      thresholdReached: false,
      createdAt: now,
    });
    budget.#record("Allocated", amount, null, "Budget allocated", now);
    return budget;
  }

  /** The ledger is only ever appended to, so a restored budget starts with no movements in memory. */
  static restore(state: BudgetState): Budget {
    return new Budget(state);
  }

  get amount(): number { return this.#amount; }
  get reserved(): number { return this.#reserved; }
  get spent(): number { return this.#spent; }
  get warningThresholdPercent(): number { return this.#warningThresholdPercent; }
  /** True while committed money is at or above the threshold; the warning is raised when this turns on. */
  get thresholdReached(): boolean { return this.#thresholdReached; }
  get movements(): readonly BudgetMovement[] { return this.#movements; }

  get figures(): BudgetFigures {
    return new BudgetFigures(this.#amount, this.#reserved, this.#spent);
  }

  get available(): number {
    return this.figures.available;
  }

  revise(amount: number, warningThresholdPercent: number, currentFinancialYear: number, now: Date): void {
    if (this.financialYear < currentFinancialYear) {
      throw new BusinessRuleError(
        "financial_year_ended",
        `Financial year ${this.financialYear} has ended; its budgets can no longer be changed.`,
      );
    }
    checkAmount(amount);
    Guard.percentage(warningThresholdPercent, "Warning threshold");
    const committed = this.figures.committed;
    if (amount < committed) {
      throw new BusinessRuleError(
        "budget_below_committed",
        `The budget cannot be set to ${Money.format(amount)}; ${Money.format(committed)} is already reserved or spent.`,
      );
    }
    const change = Money.round(amount - this.#amount);
    this.#amount = amount;
    this.#warningThresholdPercent = warningThresholdPercent;
    if (change !== 0) {
      this.#record("Revised", change, null, change > 0 ? "Budget increased" : "Budget reduced", now);
    }
    this.#updateThreshold(now);
  }

  reserve(requisitionId: number, amount: number, now: Date): void {
    Guard.positiveAmount(amount, "Reserved amount");
    const available = this.available;
    if (amount > available) {
      throw new BusinessRuleError(
        "insufficient_budget",
        `${Money.format(amount)} is needed but only ${Money.format(available)} is available.`,
      );
    }
    this.#reserved = Money.round(this.#reserved + amount);
    this.#record("Reserved", amount, requisitionId, `Reserved for requisition ${requisitionId}`, now);
    this.#updateThreshold(now);
  }

  release(requisitionId: number, amount: number, reason: string, now: Date): void {
    Guard.positiveAmount(amount, "Released amount");
    this.#ensureReserved(amount, "release");
    this.#reserved = Money.round(this.#reserved - amount);
    this.#record("Released", amount, requisitionId, `Released: requisition ${requisitionId} ${reason}`, now);
    this.#updateThreshold(now);
  }

  spend(requisitionId: number, amount: number, now: Date): void {
    Guard.positiveAmount(amount, "Spent amount");
    this.#ensureReserved(amount, "spend");
    this.#reserved = Money.round(this.#reserved - amount);
    this.#spent = Money.round(this.#spent + amount);
    this.#record("Spent", amount, requisitionId, `Spent on the order for requisition ${requisitionId}`, now);
  }

  #ensureReserved(amount: number, action: string): void {
    if (amount > this.#reserved) {
      throw new Error(`Cannot ${action} ${Money.format(amount)}; only ${Money.format(this.#reserved)} is reserved.`);
    }
  }

  #record(kind: BudgetMovementKind, amount: number, requisitionId: number | null, description: string, now: Date): void {
    this.#movements.push(new BudgetMovement(0, kind, amount, requisitionId, description, this.figures, now));
  }

  #updateThreshold(now: Date): void {
    const figures = this.figures;
    const reached = figures.hasReached(this.#warningThresholdPercent);
    if (reached && !this.#thresholdReached) {
      const threshold = this.#warningThresholdPercent;
      this.raise(
        (): BudgetThresholdReached => ({
          type: "BudgetThresholdReached",
          budgetId: this.id,
          departmentId: this.departmentId,
          categoryId: this.categoryId,
          financialYear: this.financialYear,
          amount: figures.amount,
          committed: figures.committed,
          percentUsed: figures.percentUsed,
          thresholdPercent: threshold,
          occurredAt: now,
        }),
      );
    }
    this.#thresholdReached = reached;
  }
}

function checkAmount(amount: number): number {
  Guard.nonNegativeAmount(amount, "Budget amount");
  if (amount > Budget.MaxAmount) {
    throw new BusinessRuleError("invalid_amount", `Budget amount must be at most ${Money.format(Budget.MaxAmount)}.`);
  }
  return amount;
}
