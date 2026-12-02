import { AggregateRoot } from "../common/entity.js";
import { BusinessRuleError } from "../common/errors.js";
import { Guard } from "../common/guard.js";

export interface ReferenceItemState {
  id: number;
  version: number;
  code: string;
  name: string;
  isActive: boolean;
  createdAt: Date;
}

/** Coded reference data, such as a department or a budget category, that can be switched off. */
export abstract class ReferenceItem extends AggregateRoot {
  static readonly CodeMaxLength = 20;
  static readonly NameMaxLength = 100;

  readonly code: string;
  readonly createdAt: Date;
  #name: string;
  #isActive: boolean;

  protected constructor(state: ReferenceItemState) {
    super(state.id, state.version);
    this.code = state.code;
    this.createdAt = state.createdAt;
    this.#name = state.name;
    this.#isActive = state.isActive;
  }

  protected static newState(code: string, name: string, now: Date): ReferenceItemState {
    return {
      id: 0,
      version: 0,
      code: Guard.code(code, "Code", ReferenceItem.CodeMaxLength),
      name: Guard.text(name, "Name", ReferenceItem.NameMaxLength),
      isActive: true,
      createdAt: now,
    };
  }

  abstract get kind(): string;

  get name(): string { return this.#name; }
  get isActive(): boolean { return this.#isActive; }

  rename(name: string): void {
    this.#name = Guard.text(name, "Name", ReferenceItem.NameMaxLength);
  }

  activate(): void {
    if (this.#isActive) {
      throw new BusinessRuleError(`${this.#prefix}_already_active`, `${this.kind} ${this.code} is already active.`);
    }
    this.#isActive = true;
  }

  ensureActive(): void {
    if (!this.#isActive) {
      throw new BusinessRuleError(`${this.#prefix}_inactive`, `${this.kind} ${this.code} is inactive.`);
    }
  }

  protected switchOff(): void {
    if (!this.#isActive) {
      throw new BusinessRuleError(`${this.#prefix}_already_inactive`, `${this.kind} ${this.code} is already inactive.`);
    }
    this.#isActive = false;
  }

  get #prefix(): string {
    return this.kind.toLowerCase();
  }
}

export class Department extends ReferenceItem {
  static create(code: string, name: string, now: Date): Department {
    return new Department(ReferenceItem.newState(code, name, now));
  }

  static restore(state: ReferenceItemState): Department {
    return new Department(state);
  }

  get kind(): string {
    return "Department";
  }

  /** Requisitions holding reserved money block this; drafts stay but cannot be submitted while it is inactive. */
  deactivate(requisitionsHoldingBudget: number): void {
    if (this.isActive && requisitionsHoldingBudget > 0) {
      const noun = requisitionsHoldingBudget === 1 ? "requisition" : "requisitions";
      throw new BusinessRuleError(
        "department_has_open_requisitions",
        `Department ${this.code} has ${requisitionsHoldingBudget} ${noun} holding budget and cannot be deactivated.`,
      );
    }
    this.switchOff();
  }
}

/** A spending category, such as equipment or travel. Money already reserved or spent stays when it is switched off. */
export class BudgetCategory extends ReferenceItem {
  static create(code: string, name: string, now: Date): BudgetCategory {
    return new BudgetCategory(ReferenceItem.newState(code, name, now));
  }

  static restore(state: ReferenceItemState): BudgetCategory {
    return new BudgetCategory(state);
  }

  get kind(): string {
    return "Category";
  }

  deactivate(): void {
    this.switchOff();
  }
}
