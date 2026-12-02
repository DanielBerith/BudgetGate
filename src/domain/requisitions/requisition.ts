import { BudgetChecker, type BudgetCheckResult, type BudgetDemand } from "../budgets/budget-checker.js";
import type { Budget } from "../budgets/budget.js";
import type { DateOnly } from "../common/dates.js";
import { AggregateRoot, Entity, type DomainEvent } from "../common/entity.js";
import { BusinessRuleError, NotFoundError } from "../common/errors.js";
import { Guard } from "../common/guard.js";
import { Money } from "../common/money.js";
import { StatusTransitions } from "../common/status-transitions.js";

export const RequisitionStatuses = ["Draft", "Submitted", "Approved", "Ordered", "Rejected", "Cancelled"] as const;
export type RequisitionStatus = (typeof RequisitionStatuses)[number];

export interface RequisitionLineDetails {
  categoryId: number;
  description: string;
  quantity: number;
  unitPrice: number;
}

/** One item on a requisition. The amount is quantity × unit price, rounded to cents. */
export class RequisitionLine extends Entity {
  static readonly DescriptionMaxLength = 200;
  static readonly MaxQuantity = 1_000_000;
  static readonly MaxUnitPrice = 100_000_000;

  readonly lineNumber: number;
  #categoryId = 0;
  #description = "";
  #quantity = 0;
  #unitPrice = 0;
  #amount = 0;

  private constructor(id: number, lineNumber: number) {
    super(id);
    this.lineNumber = lineNumber;
  }

  static create(lineNumber: number, details: RequisitionLineDetails): RequisitionLine {
    const line = new RequisitionLine(0, lineNumber);
    line.change(details);
    return line;
  }

  static restore(id: number, lineNumber: number, details: RequisitionLineDetails): RequisitionLine {
    const line = new RequisitionLine(id, lineNumber);
    line.#categoryId = details.categoryId;
    line.#description = details.description;
    line.#quantity = details.quantity;
    line.#unitPrice = details.unitPrice;
    line.#amount = RequisitionLine.amountFor(details.quantity, details.unitPrice);
    return line;
  }

  static amountFor(quantity: number, unitPrice: number): number {
    return Money.round(quantity * unitPrice);
  }

  get categoryId(): number { return this.#categoryId; }
  get description(): string { return this.#description; }
  get quantity(): number { return this.#quantity; }
  get unitPrice(): number { return this.#unitPrice; }
  get amount(): number { return this.#amount; }

  change(details: RequisitionLineDetails): void {
    Guard.positiveAmount(details.quantity, "Quantity");
    Guard.positiveAmount(details.unitPrice, "Unit price");
    if (details.quantity > RequisitionLine.MaxQuantity) {
      throw new BusinessRuleError("invalid_quantity", `Quantity must be at most ${Money.format(RequisitionLine.MaxQuantity)}.`);
    }
    if (details.unitPrice > RequisitionLine.MaxUnitPrice) {
      throw new BusinessRuleError("invalid_amount", `Unit price must be at most ${Money.format(RequisitionLine.MaxUnitPrice)}.`);
    }
    const amount = RequisitionLine.amountFor(details.quantity, details.unitPrice);
    if (amount === 0) {
      throw new BusinessRuleError("invalid_amount", "The line amount rounds to zero; increase the quantity or the unit price.");
    }
    this.#description = Guard.text(details.description, "Description", RequisitionLine.DescriptionMaxLength);
    this.#categoryId = details.categoryId;
    this.#quantity = details.quantity;
    this.#unitPrice = details.unitPrice;
    this.#amount = amount;
  }
}

/** Money a submitted requisition holds in one budget. It is released or spent as a whole. */
export class BudgetReservation extends Entity {
  readonly budgetId: number;
  readonly categoryId: number;
  readonly amount: number;

  constructor(id: number, budgetId: number, categoryId: number, amount: number) {
    super(id);
    this.budgetId = budgetId;
    this.categoryId = categoryId;
    this.amount = amount;
  }
}

export interface RequisitionApproved extends DomainEvent {
  readonly type: "RequisitionApproved";
  readonly requisitionId: number;
  readonly departmentId: number;
  readonly financialYear: number;
  readonly total: number;
  readonly submittedBy: string;
  readonly approvedBy: string;
}

export interface RequisitionState {
  id: number;
  version: number;
  departmentId: number;
  financialYear: number;
  title: string;
  justification: string | null;
  neededBy: DateOnly | null;
  status: RequisitionStatus;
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

const transitions = new StatusTransitions<RequisitionStatus>("Requisition", RequisitionStatuses)
  .allow("Draft", "Submitted", "Cancelled")
  .allow("Submitted", "Approved", "Rejected", "Cancelled")
  .allow("Approved", "Ordered", "Cancelled");

/**
 * A request to buy something, charged to the budgets of its department for one financial year. Submitting reserves
 * the money in every budget the lines touch, or in none of them.
 */
export class Requisition extends AggregateRoot {
  static readonly Transitions = transitions;
  static readonly TitleMaxLength = 200;
  static readonly JustificationMaxLength = 1000;
  static readonly ActorMaxLength = 100;
  static readonly ReasonMaxLength = 500;
  static readonly MaxLines = 100;

  readonly departmentId: number;
  readonly financialYear: number;
  readonly requestedBy: string;
  readonly createdAt: Date;
  #state: RequisitionState;
  readonly #lines: RequisitionLine[];
  readonly #reservations: BudgetReservation[];

  private constructor(state: RequisitionState, lines: RequisitionLine[], reservations: BudgetReservation[]) {
    super(state.id, state.version);
    this.departmentId = state.departmentId;
    this.financialYear = state.financialYear;
    this.requestedBy = state.requestedBy;
    this.createdAt = state.createdAt;
    this.#state = { ...state };
    this.#lines = [...lines].sort((a, b) => a.lineNumber - b.lineNumber);
    this.#reservations = reservations;
  }

  static create(
    departmentId: number,
    financialYear: number,
    title: string,
    justification: string | null,
    neededBy: DateOnly | null,
    requestedBy: string,
    now: Date,
  ): Requisition {
    const requisition = new Requisition(
      {
        id: 0,
        version: 0,
        departmentId,
        financialYear,
        title: "",
        justification: null,
        neededBy: null,
        status: "Draft",
        requestedBy: Guard.text(requestedBy, "Requested by", Requisition.ActorMaxLength),
        createdAt: now,
        submittedBy: null,
        submittedAt: null,
        approvedBy: null,
        approvedAt: null,
        approvalComment: null,
        rejectedBy: null,
        rejectedAt: null,
        rejectionReason: null,
        cancelledBy: null,
        cancelledAt: null,
        cancellationReason: null,
        orderNumber: null,
        orderedBy: null,
        orderedAt: null,
      },
      [],
      [],
    );
    requisition.#setDetails(title, justification, neededBy);
    return requisition;
  }

  static restore(state: RequisitionState, lines: RequisitionLine[], reservations: BudgetReservation[]): Requisition {
    return new Requisition(state, lines, reservations);
  }

  static orderNumberFor(financialYear: number, requisitionId: number): string {
    return `PO-${financialYear}-${String(requisitionId).padStart(5, "0")}`;
  }

  get title(): string { return this.#state.title; }
  get justification(): string | null { return this.#state.justification; }
  get neededBy(): DateOnly | null { return this.#state.neededBy; }
  get status(): RequisitionStatus { return this.#state.status; }
  get submittedBy(): string | null { return this.#state.submittedBy; }
  get submittedAt(): Date | null { return this.#state.submittedAt; }
  get approvedBy(): string | null { return this.#state.approvedBy; }
  get approvedAt(): Date | null { return this.#state.approvedAt; }
  get approvalComment(): string | null { return this.#state.approvalComment; }
  get rejectedBy(): string | null { return this.#state.rejectedBy; }
  get rejectedAt(): Date | null { return this.#state.rejectedAt; }
  get rejectionReason(): string | null { return this.#state.rejectionReason; }
  get cancelledBy(): string | null { return this.#state.cancelledBy; }
  get cancelledAt(): Date | null { return this.#state.cancelledAt; }
  get cancellationReason(): string | null { return this.#state.cancellationReason; }
  get orderNumber(): string | null { return this.#state.orderNumber; }
  get orderedBy(): string | null { return this.#state.orderedBy; }
  get orderedAt(): Date | null { return this.#state.orderedAt; }
  get lines(): readonly RequisitionLine[] { return this.#lines; }
  get reservations(): readonly BudgetReservation[] { return this.#reservations; }

  get total(): number {
    return Money.sum(this.#lines, (l) => l.amount);
  }

  get allowedTransitions(): RequisitionStatus[] {
    return transitions.allowedFrom(this.status);
  }

  get demands(): BudgetDemand[] {
    return this.categoryIds.map((categoryId) => ({
      categoryId,
      amount: Money.sum(this.#lines.filter((l) => l.categoryId === categoryId), (l) => l.amount),
    }));
  }

  get categoryIds(): number[] {
    return [...new Set(this.#lines.map((l) => l.categoryId))].sort((a, b) => a - b);
  }

  updateDetails(title: string, justification: string | null, neededBy: DateOnly | null): void {
    this.#ensureDraft();
    this.#setDetails(title, justification, neededBy);
  }

  addLine(details: RequisitionLineDetails): RequisitionLine {
    this.#ensureDraft();
    if (this.#lines.length >= Requisition.MaxLines) {
      throw new BusinessRuleError("too_many_lines", `A requisition can have at most ${Requisition.MaxLines} lines.`);
    }
    const next = this.#lines.reduce((max, l) => Math.max(max, l.lineNumber), 0) + 1;
    const line = RequisitionLine.create(next, details);
    this.#lines.push(line);
    return line;
  }

  updateLine(lineNumber: number, details: RequisitionLineDetails): RequisitionLine {
    this.#ensureDraft();
    const line = this.#findLine(lineNumber);
    line.change(details);
    return line;
  }

  removeLine(lineNumber: number): void {
    this.#ensureDraft();
    this.#lines.splice(this.#lines.indexOf(this.#findLine(lineNumber)), 1);
  }

  checkBudget(budgets: Iterable<Budget>): BudgetCheckResult {
    const snapshots = this.#matching(budgets).map((b) => ({ budgetId: b.id, categoryId: b.categoryId, available: b.available }));
    return BudgetChecker.check(this.demands, snapshots);
  }

  /** Reserves the money for each category in the matching budget. Nothing is reserved unless every category is covered. */
  submit(budgets: readonly Budget[], currentFinancialYear: number, by: string, now: Date): void {
    transitions.ensureCanTransition(this.status, "Submitted");
    if (this.#lines.length === 0) {
      throw new BusinessRuleError("empty_requisition", `Requisition ${this.id} has no lines.`);
    }
    if (this.financialYear < currentFinancialYear) {
      throw new BusinessRuleError(
        "financial_year_ended",
        `Financial year ${this.financialYear} has ended; requisitions can no longer be submitted against it.`,
      );
    }
    const check = this.checkBudget(budgets);
    if (!check.passes) {
      throw new BusinessRuleError("budget_check_failed", Requisition.describeFailure(check));
    }
    const submittedBy = Guard.text(by, "Submitted by", Requisition.ActorMaxLength);
    const matching = new Map(this.#matching(budgets).map((b) => [b.categoryId, b]));
    for (const line of check.lines) {
      const budget = matching.get(line.categoryId) as Budget;
      budget.reserve(this.id, line.requested, now);
      this.#reservations.push(new BudgetReservation(0, budget.id, line.categoryId, line.requested));
    }
    this.#state.status = "Submitted";
    this.#state.submittedBy = submittedBy;
    this.#state.submittedAt = now;
  }

  approve(by: string, comment: string | null, now: Date): void {
    transitions.ensureCanTransition(this.status, "Approved");
    const approver = Guard.text(by, "Approved by", Requisition.ActorMaxLength);
    const submittedBy = this.submittedBy ?? "";
    if (approver.toLowerCase() === submittedBy.toLowerCase()) {
      throw new BusinessRuleError(
        "self_approval",
        `Requisition ${this.id} was submitted by ${submittedBy} and must be approved by someone else.`,
      );
    }
    this.#state.approvalComment = Guard.optionalText(comment, "Comment", Requisition.ReasonMaxLength);
    this.#state.status = "Approved";
    this.#state.approvedBy = approver;
    this.#state.approvedAt = now;
    const total = this.total;
    this.raise(
      (): RequisitionApproved => ({
        type: "RequisitionApproved",
        requisitionId: this.id,
        departmentId: this.departmentId,
        financialYear: this.financialYear,
        total,
        submittedBy,
        approvedBy: approver,
        occurredAt: now,
      }),
    );
  }

  reject(by: string, reason: string, budgets: readonly Budget[], now: Date): void {
    transitions.ensureCanTransition(this.status, "Rejected");
    const rejectionReason = Guard.text(reason, "Reason", Requisition.ReasonMaxLength);
    const rejectedBy = Guard.text(by, "Rejected by", Requisition.ActorMaxLength);
    this.#release(budgets, "rejected", now);
    this.#state.status = "Rejected";
    this.#state.rejectedBy = rejectedBy;
    this.#state.rejectedAt = now;
    this.#state.rejectionReason = rejectionReason;
  }

  cancel(by: string, reason: string, budgets: readonly Budget[], now: Date): void {
    transitions.ensureCanTransition(this.status, "Cancelled");
    const cancellationReason = Guard.text(reason, "Reason", Requisition.ReasonMaxLength);
    const cancelledBy = Guard.text(by, "Cancelled by", Requisition.ActorMaxLength);
    this.#release(budgets, "cancelled", now);
    this.#state.status = "Cancelled";
    this.#state.cancelledBy = cancelledBy;
    this.#state.cancelledAt = now;
    this.#state.cancellationReason = cancellationReason;
  }

  convertToOrder(by: string, budgets: readonly Budget[], now: Date): void {
    transitions.ensureCanTransition(this.status, "Ordered");
    const orderedBy = Guard.text(by, "Ordered by", Requisition.ActorMaxLength);
    for (const reservation of this.#reservations) {
      budgetFor(reservation, budgets).spend(this.id, reservation.amount, now);
    }
    this.#state.status = "Ordered";
    this.#state.orderNumber = Requisition.orderNumberFor(this.financialYear, this.id);
    this.#state.orderedBy = orderedBy;
    this.#state.orderedAt = now;
  }

  static describeFailure(check: BudgetCheckResult): string {
    const parts = check.lines
      .filter((l) => !l.isCovered)
      .map((l) =>
        l.hasBudget
          ? `category ${l.categoryId} needs ${Money.format(l.requested)} but only ${Money.format(l.available)} is available`
          : `category ${l.categoryId} has no budget`,
      );
    return `The budget check failed: ${parts.join("; ")}.`;
  }

  #matching(budgets: Iterable<Budget>): Budget[] {
    return [...budgets].filter((b) => b.departmentId === this.departmentId && b.financialYear === this.financialYear);
  }

  #release(budgets: readonly Budget[], reason: string, now: Date): void {
    for (const reservation of this.#reservations) {
      budgetFor(reservation, budgets).release(this.id, reservation.amount, reason, now);
    }
  }

  #findLine(lineNumber: number): RequisitionLine {
    const line = this.#lines.find((l) => l.lineNumber === lineNumber);
    if (!line) {
      throw new NotFoundError("Requisition line", lineNumber);
    }
    return line;
  }

  #ensureDraft(): void {
    if (this.status !== "Draft") {
      throw new BusinessRuleError("requisition_not_draft", `Requisition ${this.id} is ${this.status}; only drafts can be changed.`);
    }
  }

  #setDetails(title: string, justification: string | null, neededBy: DateOnly | null): void {
    const newTitle = Guard.text(title, "Title", Requisition.TitleMaxLength);
    this.#state.justification = Guard.optionalText(justification, "Justification", Requisition.JustificationMaxLength);
    this.#state.title = newTitle;
    this.#state.neededBy = neededBy;
  }
}

function budgetFor(reservation: BudgetReservation, budgets: readonly Budget[]): Budget {
  const budget = budgets.find((b) => b.id === reservation.budgetId);
  if (!budget) {
    throw new Error(`Budget ${reservation.budgetId} holding the reservation was not supplied.`);
  }
  return budget;
}
