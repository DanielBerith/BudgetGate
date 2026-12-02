import { describe, expect, it } from "vitest";
import { InvalidStatusTransitionError, NotFoundError } from "../../../src/domain/common/errors.js";
import { Requisition, RequisitionLine, type RequisitionApproved, type RequisitionStatus } from "../../../src/domain/requisitions/requisition.js";
import { approved, budget, DepartmentId, draft, Equipment, Later, line, Now, ruleError, submitted, Training, Travel, Year } from "../support/test-data.js";

describe("a new requisition", () => {
  it("is a draft with trimmed details and no lines", () => {
    const requisition = Requisition.create(DepartmentId, Year, "  Laptops ", "  For new starters ", "2026-07-01", " requester1 ", Now);
    expect(requisition).toMatchObject({
      departmentId: DepartmentId,
      financialYear: Year,
      title: "Laptops",
      justification: "For new starters",
      neededBy: "2026-07-01",
      status: "Draft",
      requestedBy: "requester1",
      total: 0,
      createdAt: Now,
    });
    expect(requisition.allowedTransitions).toEqual(["Submitted", "Cancelled"]);
  });

  it("needs a title and keeps texts within their limits", () => {
    expect(ruleError(() => Requisition.create(DepartmentId, Year, " ", null, null, "requester1", Now)).message).toBe("Title is required.");
    expect(ruleError(() => Requisition.create(DepartmentId, Year, "x".repeat(201), null, null, "requester1", Now)).code).toBe("too_long");
    expect(ruleError(() => Requisition.create(DepartmentId, Year, "Title", "x".repeat(1001), null, "requester1", Now)).code).toBe("too_long");
    expect(Requisition.create(DepartmentId, Year, "Title", "   ", null, "requester1", Now).justification).toBeNull();
  });

  it("numbers orders by year and id", () => {
    expect(Requisition.orderNumberFor(2026, 12)).toBe("PO-2026-00012");
    expect(Requisition.orderNumberFor(2027, 123456)).toBe("PO-2027-123456");
  });
});

describe("lines", () => {
  it("cost quantity times unit price, rounded half away from zero", () => {
    expect(RequisitionLine.amountFor(3, 1_450)).toBe(4_350);
    expect(RequisitionLine.amountFor(2.5, 3.33)).toBe(8.33);
    expect(RequisitionLine.amountFor(0.5, 0.01)).toBe(0.01);
    expect(RequisitionLine.amountFor(1.5, 1.01)).toBe(1.52);
  });

  it("add up to the total and are numbered in order", () => {
    const requisition = draft(line(Equipment, 2, 100), line(Travel, 1, 49.99));
    expect(requisition.total).toBe(249.99);
    expect(requisition.lines.map((l) => [l.lineNumber, l.amount])).toEqual([
      [1, 200],
      [2, 49.99],
    ]);
  });

  it("keep their numbers when one is removed, and new ones follow the highest", () => {
    const requisition = draft(line(Equipment, 1, 1), line(Equipment, 1, 2), line(Equipment, 1, 3));
    requisition.removeLine(2);
    requisition.addLine(line(Equipment, 1, 4));
    expect(requisition.lines.map((l) => l.lineNumber)).toEqual([1, 3, 4]);
    requisition.removeLine(4);
    requisition.addLine(line(Equipment, 1, 5));
    expect(requisition.lines.map((l) => l.lineNumber)).toEqual([1, 3, 4]);
    expect(requisition.total).toBe(9);
  });

  it("can be changed while the requisition is a draft", () => {
    const requisition = draft(line(Equipment, 1, 10));
    const changed = requisition.updateLine(1, line(Travel, 3, 20, "  Train ticket "));
    expect(changed).toMatchObject({ categoryId: Travel, description: "Train ticket", quantity: 3, unitPrice: 20, amount: 60 });
    expect(requisition.total).toBe(60);
    expect(() => requisition.updateLine(9, line(Travel, 1, 1))).toThrow(NotFoundError);
    expect(() => requisition.removeLine(9)).toThrow("Requisition line 9 was not found.");
  });

  it.each([
    [line(Equipment, 0, 10), "invalid_amount", "Quantity must be greater than zero."],
    [line(Equipment, 1, -1), "invalid_amount", "Unit price must be greater than zero."],
    [line(Equipment, 1.001, 1), "invalid_amount", "Quantity can have at most 2 decimals."],
    [line(Equipment, 1_000_000.01, 1), "invalid_quantity", "Quantity must be at most 1000000.00."],
    [line(Equipment, 1, 100_000_000.01), "invalid_amount", "Unit price must be at most 100000000.00."],
    [line(Equipment, 0.01, 0.01), "invalid_amount", "The line amount rounds to zero; increase the quantity or the unit price."],
    [line(Equipment, 1, 1, " "), "required", "Description is required."],
  ])("are refused when invalid %#", (details, code, message) => {
    const error = ruleError(() => draft(details));
    expect([error.code, error.message]).toEqual([code, message]);
  });

  it("leave the line unchanged when a change is refused", () => {
    const requisition = draft(line(Equipment, 2, 10));
    ruleError(() => requisition.updateLine(1, line(Travel, 0, 10)));
    expect(requisition.lines[0]).toMatchObject({ categoryId: Equipment, quantity: 2, amount: 20 });
  });

  it("are limited to 100", () => {
    const requisition = draft();
    for (let i = 0; i < Requisition.MaxLines; i++) {
      requisition.addLine(line(Equipment, 1, 1));
    }
    expect(ruleError(() => requisition.addLine(line(Equipment, 1, 1))).message).toBe("A requisition can have at most 100 lines.");
  });

  it("are added up per category for the budget check", () => {
    const requisition = draft(line(Travel, 1, 10), line(Equipment, 2, 5), line(Travel, 1, 0.05));
    expect(requisition.demands).toEqual([
      { categoryId: Equipment, amount: 10 },
      { categoryId: Travel, amount: 10.05 },
    ]);
    expect(requisition.categoryIds).toEqual([Equipment, Travel]);
  });
});

describe("the budget check", () => {
  it("only uses budgets of the requisition's department and year", () => {
    const requisition = draft(line(Equipment, 1, 100));
    const check = requisition.checkBudget([budget(Equipment, 500, { departmentId: 2 }), budget(Equipment, 500, { year: Year + 1 })]);
    expect(check.lines[0]?.hasBudget).toBe(false);
    expect(requisition.checkBudget([budget(Equipment, 500)]).passes).toBe(true);
  });

  it("changes nothing", () => {
    const equipment = budget(Equipment, 50);
    draft(line(Equipment, 1, 100)).checkBudget([equipment]);
    expect(equipment.reserved).toBe(0);
  });
});

describe("submitting", () => {
  it("reserves the money for each category in its budget", () => {
    const equipment = budget(Equipment, 1_000);
    const travel = budget(Travel, 500);
    const requisition = draft(line(Equipment, 2, 150), line(Travel, 1, 80), line(Equipment, 1, 20));
    requisition.submit([equipment, travel], Year, "requester1", Later);

    expect(requisition).toMatchObject({ status: "Submitted", submittedBy: "requester1", submittedAt: Later });
    expect(requisition.reservations.map((r) => [r.budgetId, r.categoryId, r.amount])).toEqual([
      [equipment.id, Equipment, 320],
      [travel.id, Travel, 80],
    ]);
    expect([equipment.reserved, travel.reserved]).toEqual([320, 80]);
    expect(equipment.movements.at(-1)?.requisitionId).toBe(requisition.id);
  });

  it("reserves nothing unless every category is covered", () => {
    const equipment = budget(Equipment, 1_000);
    const travel = budget(Travel, 50);
    const requisition = draft(line(Equipment, 1, 100), line(Travel, 1, 80), line(Training, 1, 10));
    const error = ruleError(() => requisition.submit([equipment, travel], Year, "requester1", Now));
    expect(error.code).toBe("budget_check_failed");
    expect(error.message).toBe(
      `The budget check failed: category ${Travel} needs 80.00 but only 50.00 is available; category ${Training} has no budget.`,
    );
    expect([equipment.reserved, travel.reserved, requisition.status]).toEqual([0, 0, "Draft"]);
  });

  it("refuses a requisition without lines", () => {
    const requisition = draft();
    const error = ruleError(() => requisition.submit([], Year, "requester1", Now));
    expect([error.code, error.message]).toEqual(["empty_requisition", `Requisition ${requisition.id} has no lines.`]);
  });

  it("refuses a requisition for a year that has ended", () => {
    const requisition = draft(line(Equipment, 1, 1));
    expect(ruleError(() => requisition.submit([budget(Equipment, 10)], Year + 1, "requester1", Now)).code).toBe("financial_year_ended");
  });

  it("happens only once", () => {
    const equipment = budget(Equipment, 1_000);
    const requisition = submitted([equipment], line(Equipment, 1, 100));
    expect(() => requisition.submit([equipment], Year, "requester1", Now)).toThrow("Requisition cannot move from Submitted to Submitted.");
    expect(equipment.reserved).toBe(100);
  });

  it("freezes the details and lines", () => {
    const requisition = submitted([budget(Equipment, 1_000)], line(Equipment, 1, 100));
    for (const act of [
      () => requisition.updateDetails("New", null, null),
      () => requisition.addLine(line(Equipment, 1, 1)),
      () => requisition.updateLine(1, line(Equipment, 1, 1)),
      () => requisition.removeLine(1),
    ]) {
      const error = ruleError(act);
      expect([error.code, error.message]).toEqual(["requisition_not_draft", `Requisition ${requisition.id} is Submitted; only drafts can be changed.`]);
    }
  });
});

describe("approving", () => {
  it("records the approver and raises RequisitionApproved", () => {
    const requisition = submitted([budget(Equipment, 1_000)], line(Equipment, 2, 50));
    requisition.approve("approver1", "  Fine ", Later);
    expect(requisition).toMatchObject({ status: "Approved", approvedBy: "approver1", approvedAt: Later, approvalComment: "Fine" });
    const [event] = requisition.dequeueEvents() as RequisitionApproved[];
    expect(event).toEqual({
      type: "RequisitionApproved",
      requisitionId: requisition.id,
      departmentId: DepartmentId,
      financialYear: Year,
      total: 100,
      submittedBy: "requester1",
      approvedBy: "approver1",
      occurredAt: Later,
    });
  });

  it("must be done by someone other than the submitter", () => {
    const requisition = submitted([budget(Equipment, 1_000)], line(Equipment, 1, 1));
    const error = ruleError(() => requisition.approve(" Requester1 ", null, Now));
    expect([error.code, error.message]).toEqual(["self_approval", `Requisition ${requisition.id} was submitted by requester1 and must be approved by someone else.`]);
    expect(requisition.status).toBe("Submitted");
    expect(requisition.hasEvents).toBe(false);
  });

  it("keeps an empty comment as none", () => {
    const requisition = submitted([budget(Equipment, 1_000)], line(Equipment, 1, 1));
    requisition.approve("approver1", "  ", Now);
    expect(requisition.approvalComment).toBeNull();
  });
});

describe("rejecting and cancelling", () => {
  it("rejects a submitted requisition with a reason and releases its money", () => {
    const equipment = budget(Equipment, 1_000);
    const requisition = submitted([equipment], line(Equipment, 1, 300));
    requisition.reject("approver1", " Over the limit ", [equipment], Later);
    expect(requisition).toMatchObject({ status: "Rejected", rejectedBy: "approver1", rejectedAt: Later, rejectionReason: "Over the limit" });
    expect(equipment.reserved).toBe(0);
    expect(equipment.movements.at(-1)?.description).toBe(`Released: requisition ${requisition.id} rejected`);
  });

  it("needs a reason to reject, and changes nothing without one", () => {
    const equipment = budget(Equipment, 1_000);
    const requisition = submitted([equipment], line(Equipment, 1, 300));
    expect(ruleError(() => requisition.reject("approver1", " ", [equipment], Now)).message).toBe("Reason is required.");
    expect([requisition.status, equipment.reserved]).toEqual(["Submitted", 300]);
  });

  it.each<[string, (budgets: ReturnType<typeof budget>[]) => Requisition, number]>([
    ["a draft", () => draft(line(Equipment, 1, 300)), 0],
    ["a submitted requisition", (budgets) => submitted(budgets, line(Equipment, 1, 300)), 300],
    ["an approved requisition", (budgets) => approved(budgets, line(Equipment, 1, 300)), 300],
  ])("cancels %s and releases what it held", (_, make, held) => {
    const equipment = budget(Equipment, 1_000);
    const requisition = make([equipment]);
    expect(equipment.reserved).toBe(held);
    requisition.cancel("requester1", "Plans changed", [equipment], Later);
    expect(requisition).toMatchObject({ status: "Cancelled", cancelledBy: "requester1", cancellationReason: "Plans changed" });
    expect(equipment.reserved).toBe(0);
  });

  it("needs every budget holding a reservation", () => {
    const equipment = budget(Equipment, 1_000);
    const requisition = submitted([equipment], line(Equipment, 1, 300));
    expect(() => requisition.cancel("requester1", "Gone", [], Now)).toThrow(`Budget ${equipment.id} holding the reservation was not supplied.`);
  });
});

describe("ordering", () => {
  it("turns the reservation into spend and numbers the order", () => {
    const equipment = budget(Equipment, 1_000);
    const travel = budget(Travel, 1_000);
    const requisition = approved([equipment, travel], line(Equipment, 1, 300), line(Travel, 1, 120));
    requisition.convertToOrder("buyer1", [equipment, travel], Later);
    expect(requisition).toMatchObject({
      status: "Ordered",
      orderNumber: `PO-2026-${String(requisition.id).padStart(5, "0")}`,
      orderedBy: "buyer1",
      orderedAt: Later,
      allowedTransitions: [],
    });
    expect([equipment.reserved, equipment.spent, travel.spent]).toEqual([0, 300, 120]);
  });
});

describe("the status table", () => {
  const table: [RequisitionStatus, RequisitionStatus[]][] = [
    ["Draft", ["Submitted", "Cancelled"]],
    ["Submitted", ["Approved", "Rejected", "Cancelled"]],
    ["Approved", ["Ordered", "Cancelled"]],
    ["Ordered", []],
    ["Rejected", []],
    ["Cancelled", []],
  ];

  it.each(table)("allows from %s only %j", (from, to) => {
    expect(Requisition.Transitions.allowedFrom(from)).toEqual(to);
  });

  it("refuses an order before approval with a transition error", () => {
    const equipment = budget(Equipment, 1_000);
    const requisition = submitted([equipment], line(Equipment, 1, 10));
    expect(() => requisition.convertToOrder("buyer1", [equipment], Now)).toThrow(InvalidStatusTransitionError);
    expect(() => draft().approve("approver1", null, Now)).toThrow("Requisition cannot move from Draft to Approved.");
  });
});
