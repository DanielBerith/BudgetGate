import { afterAll, beforeAll, describe, expect, it } from "vitest";
import { ok, problem } from "./support/client.js";
import { startApp, Year, type TestApp } from "./support/harness.js";

describe("submitting a requisition", () => {
  let t: TestApp;

  beforeAll(async () => {
    t = await startApp();
  });

  afterAll(async () => {
    await t.close();
  });

  it("reserves the money in the budget of each category", async () => {
    const { departmentId, categoryId, budget } = await t.api.setup(1_000);
    const other = await t.api.category();
    const otherBudget = await t.api.budget(departmentId, other.id, 500);
    const draft = await t.api.draft(departmentId, [
      [categoryId, 2, 150],
      [other.id, 1, 120],
      [categoryId, 1, 50],
    ]);

    const submitted = ok(await t.client.post(`/api/requisitions/${draft.id}/submit`));
    expect(submitted).toMatchObject({ status: "Submitted", submittedBy: "requester1", allowedTransitions: ["Approved", "Rejected", "Cancelled"] });
    expect(submitted.reservations).toEqual([
      { budgetId: budget.id, categoryId, categoryCode: expect.any(String), amount: 350 },
      { budgetId: otherBudget.id, categoryId: other.id, categoryCode: other.code, amount: 120 },
    ]);
    expect((await t.api.getBudget(budget.id)).figures).toMatchObject({ reserved: 350, available: 650, percentUsed: 35 });
    expect((await t.api.getBudget(otherBudget.id)).figures).toMatchObject({ reserved: 120, available: 380 });
  });

  it("refuses with the full budget check when a category is not covered, and reserves nothing", async () => {
    const { departmentId, categoryId, budget } = await t.api.setup(1_000);
    const short = await t.api.category();
    const shortBudget = await t.api.budget(departmentId, short.id, 100);
    const unbudgeted = await t.api.category();
    const draft = await t.api.draft(departmentId, [
      [categoryId, 1, 400],
      [short.id, 1, 150.5],
      [unbudgeted.id, 2, 10],
    ]);

    const body = problem(await t.client.post(`/api/requisitions/${draft.id}/submit`), 422);
    expect(body).toMatchObject({ title: "The budgets cannot cover the requisition.", code: "budget_check_failed" });
    expect(body.detail).toBe(`The budget check failed: ${short.code} needs 150.50 but only 100.00 is available; ${unbudgeted.code} has no budget for 2026/27.`);
    expect(body.budgetCheck).toMatchObject({ requisitionId: draft.id, financialYear: Year, passes: false, totalRequested: 570.5, totalShortfall: 70.5 });
    expect(body.budgetCheck.lines).toEqual([
      expect.objectContaining({ categoryId, requested: 400, budgetId: budget.id, available: 1_000, shortfall: 0, isCovered: true }),
      expect.objectContaining({ categoryId: short.id, requested: 150.5, budgetId: shortBudget.id, available: 100, shortfall: 50.5, isCovered: false }),
      expect.objectContaining({ categoryId: unbudgeted.id, categoryName: unbudgeted.name, budgetId: null, hasBudget: false, shortfall: 20 }),
    ]);

    expect((await t.api.getBudget(budget.id)).figures.reserved).toBe(0);
    expect((await t.client.getOk(`/api/requisitions/${draft.id}`)).status).toBe("Draft");
  });

  it("offers the same check without side effects", async () => {
    const { departmentId, categoryId, budget } = await t.api.setup(1_000);
    const draft = await t.api.draft(departmentId, [[categoryId, 5, 100]]);
    const check = await t.client.getOk(`/api/requisitions/${draft.id}/budget-check`);
    expect(check).toMatchObject({ passes: true, totalRequested: 500, totalShortfall: 0, financialYearLabel: "2026/27" });
    expect((await t.api.getBudget(budget.id)).figures.reserved).toBe(0);

    const empty = await t.api.draft(departmentId, []);
    expect(await t.client.getOk(`/api/requisitions/${empty.id}/budget-check`)).toMatchObject({ passes: false, lines: [] });
  });

  it("only counts the budgets of the requisition's own department and year", async () => {
    const { departmentId, categoryId } = await t.api.setup(1_000);
    const otherDepartment = await t.api.department();
    const draft = await t.api.draft(otherDepartment.id, [[categoryId, 1, 10]]);
    const check = await t.client.getOk(`/api/requisitions/${draft.id}/budget-check`);
    expect(check.lines[0].hasBudget).toBe(false);
    const nextYear = await t.api.draft(departmentId, [[categoryId, 1, 10]], { financialYear: Year + 1 });
    problem(await t.client.post(`/api/requisitions/${nextYear.id}/submit`), 422);
  });

  it("refuses a requisition without lines", async () => {
    const { departmentId } = await t.api.setup();
    const empty = await t.api.draft(departmentId, []);
    const body = problem(await t.client.post(`/api/requisitions/${empty.id}/submit`), 422);
    expect(body).toMatchObject({ code: "empty_requisition", detail: `Requisition ${empty.id} has no lines.` });
  });

  it("refuses a draft that uses a category switched off since", async () => {
    const { departmentId, categoryId } = await t.api.setup();
    const draft = await t.api.draft(departmentId, [[categoryId, 1, 10]]);
    ok(await t.client.post(`/api/categories/${categoryId}/deactivate`));
    expect(problem(await t.client.post(`/api/requisitions/${draft.id}/submit`), 422).code).toBe("category_inactive");
  });

  it("allows a requisition to be submitted only once", async () => {
    const { departmentId, categoryId, budget } = await t.api.setup(1_000);
    const submitted = await t.api.submitted(departmentId, [[categoryId, 1, 100]]);
    const body = problem(await t.client.post(`/api/requisitions/${submitted.id}/submit`), 409);
    expect(body).toMatchObject({ code: "invalid_status_transition", detail: "Requisition cannot move from Submitted to Submitted." });
    expect((await t.api.getBudget(budget.id)).figures.reserved).toBe(100);
  });

  it("uses money released by a rejection for the next submission", async () => {
    const { departmentId, categoryId, budget } = await t.api.setup(500);
    const first = await t.api.submitted(departmentId, [[categoryId, 1, 400]]);
    const second = await t.api.draft(departmentId, [[categoryId, 1, 300]]);
    problem(await t.client.post(`/api/requisitions/${second.id}/submit`), 422);
    ok(await t.client.as("approver1").post(`/api/requisitions/${first.id}/reject`, { reason: "Wrong supplier" }));
    ok(await t.client.post(`/api/requisitions/${second.id}/submit`));
    expect((await t.api.getBudget(budget.id)).figures).toMatchObject({ reserved: 300, available: 200 });
  });
});

describe("requisitions for a financial year that has ended", () => {
  it("cannot be submitted", async () => {
    const t = await startApp();
    try {
      const { departmentId, categoryId } = await t.api.setup();
      const draft = await t.api.draft(departmentId, [[categoryId, 1, 10]]);
      t.clock.set(new Date("2027-04-01T00:00:00Z"));
      const body = problem(await t.client.post(`/api/requisitions/${draft.id}/submit`), 422);
      expect(body).toMatchObject({
        code: "financial_year_ended",
        detail: "Financial year 2026 has ended; requisitions can no longer be submitted against it.",
      });
      ok(await t.client.post(`/api/requisitions/${draft.id}/cancel`, { reason: "Year closed" }));
    } finally {
      await t.close();
    }
  });
});
