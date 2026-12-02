import { afterAll, beforeAll, describe, expect, it } from "vitest";
import { fieldErrors, ok, problem } from "./support/client.js";
import { startApp, StartTime, type TestApp } from "./support/harness.js";

describe("approving, rejecting, cancelling and ordering", () => {
  let t: TestApp;
  let departmentId: number;
  let categoryId: number;
  let budgetId: number;

  beforeAll(async () => {
    t = await startApp();
    const setup = await t.api.setup(1_000_000);
    departmentId = setup.departmentId;
    categoryId = setup.categoryId;
    budgetId = setup.budget.id;
  });

  afterAll(async () => {
    await t.close();
  });

  const approver = () => t.client.as("approver1");

  it("approves with an optional comment", async () => {
    const submitted = await t.api.submitted(departmentId, [[categoryId, 1, 100]]);
    const approved = ok(await approver().post(`/api/requisitions/${submitted.id}/approve`, { comment: "  Go ahead " }));
    expect(approved).toMatchObject({
      status: "Approved",
      approvedBy: "approver1",
      approvedAt: StartTime.toISOString(),
      approvalComment: "Go ahead",
      allowedTransitions: ["Ordered", "Cancelled"],
    });
    const other = await t.api.submitted(departmentId, [[categoryId, 1, 100]]);
    expect(ok(await approver().post(`/api/requisitions/${other.id}/approve`)).approvalComment).toBeNull();
  });

  it("does not let the submitter approve, whatever the case of the name", async () => {
    const submitted = await t.api.submitted(departmentId, [[categoryId, 1, 100]]);
    const body = problem(await t.client.as("REQUESTER1").post(`/api/requisitions/${submitted.id}/approve`, {}), 422);
    expect(body).toMatchObject({
      code: "self_approval",
      detail: `Requisition ${submitted.id} was submitted by requester1 and must be approved by someone else.`,
    });
    const tooLong = problem(await approver().post(`/api/requisitions/${submitted.id}/approve`, { comment: "x".repeat(501) }), 400);
    expect(fieldErrors(tooLong, "comment")).toEqual(["Must be at most 500 characters."]);
  });

  it("rejects with a reason and releases the money", async () => {
    const before = (await t.api.getBudget(budgetId)).figures.reserved;
    const submitted = await t.api.submitted(departmentId, [[categoryId, 3, 100]]);
    expect((await t.api.getBudget(budgetId)).figures.reserved).toBe(before + 300);
    const missing = problem(await approver().post(`/api/requisitions/${submitted.id}/reject`, { reason: "  " }), 400);
    expect(fieldErrors(missing, "reason")).toEqual(["Required."]);
    const rejected = ok(await approver().post(`/api/requisitions/${submitted.id}/reject`, { reason: "Buy refurbished" }));
    expect(rejected).toMatchObject({ status: "Rejected", rejectedBy: "approver1", rejectionReason: "Buy refurbished", allowedTransitions: [] });
    expect((await t.api.getBudget(budgetId)).figures.reserved).toBe(before);
  });

  it("cancels a draft, a submitted or an approved requisition, releasing any reservation", async () => {
    const before = (await t.api.getBudget(budgetId)).figures.reserved;
    const draft = await t.api.draft(departmentId, [[categoryId, 1, 10]]);
    const submitted = await t.api.submitted(departmentId, [[categoryId, 1, 20]]);
    const approved = await t.api.approved(departmentId, [[categoryId, 1, 30]]);
    for (const requisition of [draft, submitted, approved]) {
      const cancelled = ok(await t.client.post(`/api/requisitions/${requisition.id}/cancel`, { reason: "Plans changed" }));
      expect(cancelled).toMatchObject({ status: "Cancelled", cancelledBy: "requester1", cancellationReason: "Plans changed" });
    }
    expect((await t.api.getBudget(budgetId)).figures.reserved).toBe(before);
    problem(await t.client.post(`/api/requisitions/${draft.id}/cancel`, {}), 400);
  });

  it("turns an approved requisition into an order and the reservation into spend", async () => {
    const before = (await t.api.getBudget(budgetId)).figures;
    const approved = await t.api.approved(departmentId, [[categoryId, 2, 250]]);
    const ordered = ok(await t.client.as("buyer1").post(`/api/requisitions/${approved.id}/order`));
    expect(ordered).toMatchObject({
      status: "Ordered",
      orderNumber: `PO-2026-${String(approved.id).padStart(5, "0")}`,
      orderedBy: "buyer1",
      allowedTransitions: [],
    });
    const after = (await t.api.getBudget(budgetId)).figures;
    expect(after.spent).toBe(before.spent + 500);
    expect(after.reserved).toBe(before.reserved);
  });

  it("refuses every change the status table does not allow", async () => {
    const draft = await t.api.draft(departmentId, [[categoryId, 1, 10]]);
    const submitted = await t.api.submitted(departmentId, [[categoryId, 1, 10]]);
    const approved = await t.api.approved(departmentId, [[categoryId, 1, 10]]);
    const ordered = await t.api.approved(departmentId, [[categoryId, 1, 10]]);
    ok(await t.client.post(`/api/requisitions/${ordered.id}/order`));

    const cases: [number, string, string, unknown][] = [
      [draft.id, "approve", "Draft to Approved", {}],
      [draft.id, "reject", "Draft to Rejected", { reason: "No" }],
      [draft.id, "order", "Draft to Ordered", undefined],
      [submitted.id, "order", "Submitted to Ordered", undefined],
      [approved.id, "approve", "Approved to Approved", {}],
      [approved.id, "reject", "Approved to Rejected", { reason: "No" }],
      [ordered.id, "cancel", "Ordered to Cancelled", { reason: "No" }],
      [ordered.id, "submit", "Ordered to Submitted", undefined],
    ];
    for (const [id, action, change, body] of cases) {
      const response = await approver().post(`/api/requisitions/${id}/${action}`, body);
      expect(problem(response, 409)).toMatchObject({
        title: "Invalid status transition.",
        code: "invalid_status_transition",
        detail: `Requisition cannot move from ${change}.`,
      });
    }
  });

  it("records the approval for the event subscribers", async () => {
    t.events.clear();
    const approved = await t.api.approved(departmentId, [[categoryId, 4, 25]]);
    expect(t.events.received("RequisitionApproved")).toEqual([
      expect.objectContaining({
        requisitionId: approved.id,
        departmentId,
        financialYear: 2026,
        total: 100,
        submittedBy: "requester1",
        approvedBy: "approver1",
      }),
    ]);
  });
});
