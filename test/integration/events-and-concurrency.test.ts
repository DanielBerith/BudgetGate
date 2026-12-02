import { eq } from "drizzle-orm";
import { afterEach, beforeEach, describe, expect, it } from "vitest";
import { ConflictError } from "../../src/application/common/errors.js";
import type { BudgetThresholdReached } from "../../src/domain/budgets/budget.js";
import { ChangeTracker } from "../../src/infrastructure/persistence/change-tracker.js";
import { createRepositories } from "../../src/infrastructure/persistence/repositories.js";
import { budgets } from "../../src/infrastructure/persistence/schema.js";
import { ok, problem } from "./support/client.js";
import { startApp, type TestApp } from "./support/harness.js";

describe("budget threshold events", () => {
  let t: TestApp;

  beforeEach(async () => {
    t = await startApp();
  });

  afterEach(() => t.close());

  it("are raised once when committed money reaches the threshold, and again only after it falls back", async () => {
    const { departmentId, categoryId, budget } = await t.api.setup(1_000);
    await t.api.submitted(departmentId, [[categoryId, 1, 500]]);
    expect(t.events.received("BudgetThresholdReached")).toEqual([]);

    const second = await t.api.submitted(departmentId, [[categoryId, 1, 300]]);
    const raised = t.events.received<BudgetThresholdReached>("BudgetThresholdReached");
    expect(raised).toEqual([
      expect.objectContaining({
        budgetId: budget.id,
        departmentId,
        categoryId,
        financialYear: 2026,
        amount: 1_000,
        committed: 800,
        percentUsed: 80,
        thresholdPercent: 80,
      }),
    ]);
    expect((await t.api.getBudget(budget.id)).thresholdReached).toBe(true);

    await t.api.submitted(departmentId, [[categoryId, 1, 100]]);
    expect(t.events.received("BudgetThresholdReached")).toHaveLength(1);

    ok(await t.client.post(`/api/requisitions/${second.id}/cancel`, { reason: "Not needed" }));
    expect((await t.api.getBudget(budget.id)).thresholdReached).toBe(false);

    await t.api.submitted(departmentId, [[categoryId, 1, 250]]);
    expect(t.events.received<BudgetThresholdReached>("BudgetThresholdReached").map((e) => e.committed)).toEqual([800, 850]);
  });

  it("are raised when a revision brings the budget down to the threshold", async () => {
    const { departmentId, categoryId, budget } = await t.api.setup(1_000, { warningThresholdPercent: 50 });
    await t.api.submitted(departmentId, [[categoryId, 1, 400]]);
    ok(await t.client.put(`/api/budgets/${budget.id}`, { amount: 800 }));
    expect(t.events.received<BudgetThresholdReached>("BudgetThresholdReached")).toEqual([
      expect.objectContaining({ amount: 800, committed: 400, percentUsed: 50, thresholdPercent: 50 }),
    ]);
  });

  it("are not raised by spending money that was already reserved", async () => {
    const { departmentId, categoryId } = await t.api.setup(1_000);
    const approved = await t.api.approved(departmentId, [[categoryId, 1, 900]]);
    t.events.clear();
    ok(await t.client.post(`/api/requisitions/${approved.id}/order`));
    expect(t.events.received("BudgetThresholdReached")).toEqual([]);
  });

  it("are not published for a refused submission", async () => {
    const { departmentId, categoryId } = await t.api.setup(1_000);
    const other = await t.api.category();
    const draft = await t.api.draft(departmentId, [
      [categoryId, 1, 900],
      [other.id, 1, 10],
    ]);
    problem(await t.client.post(`/api/requisitions/${draft.id}/submit`), 422);
    expect(t.events.events).toEqual([]);
  });

  it("are published after the change is saved, so a failing subscriber does not undo it", async () => {
    t.app.events.register("RequisitionApproved", () => {
      throw new Error("Subscriber failed");
    });
    const { departmentId, categoryId } = await t.api.setup(1_000);
    const approved = await t.api.approved(departmentId, [[categoryId, 1, 100]]);
    expect((await t.client.getOk(`/api/requisitions/${approved.id}`)).status).toBe("Approved");
    expect(t.events.received("RequisitionApproved")).toHaveLength(1);
  });
});

describe("concurrency", () => {
  let t: TestApp;

  beforeEach(async () => {
    t = await startApp();
  });

  afterEach(() => t.close());

  function session(actor: string) {
    const tracker = new ChangeTracker(t.database.db, actor, t.clock.now());
    return { tracker, repositories: createRepositories({ db: t.database.db, tracker, now: t.clock.now() }) };
  }

  const versionOf = (id: number) => t.database.db.select({ version: budgets.version }).from(budgets).where(eq(budgets.id, id)).get()?.version;

  it("lets exactly the affordable submissions through when they arrive together", async () => {
    const { departmentId, categoryId, budget } = await t.api.setup(1_000);
    const drafts = [];
    for (let i = 0; i < 6; i++) {
      drafts.push(await t.api.draft(departmentId, [[categoryId, 1, 300]]));
    }
    const responses = await Promise.all(drafts.map((d) => t.client.post(`/api/requisitions/${d.id}/submit`)));

    expect(responses.filter((r) => r.status === 200)).toHaveLength(3);
    expect(responses.filter((r) => r.status === 422).every((r) => r.body.code === "budget_check_failed")).toBe(true);
    expect((await t.api.getBudget(budget.id)).figures).toMatchObject({ reserved: 900, available: 100 });
    const reserved = await t.client.getOk(`/api/budgets/${budget.id}/movements?kind=Reserved`);
    expect(reserved.totalCount).toBe(3);
  });

  it("keeps a revision and a submission arriving together consistent", async () => {
    const { departmentId, categoryId, budget } = await t.api.setup(1_000);
    const draft = await t.api.draft(departmentId, [[categoryId, 1, 700]]);
    const [revision, submission] = await Promise.all([
      t.client.put(`/api/budgets/${budget.id}`, { amount: 500 }),
      t.client.post(`/api/requisitions/${draft.id}/submit`),
    ]);
    const codes = [revision, submission].filter((r) => r.status === 422).map((r) => r.body.code);
    expect(codes.length).toBe(1);
    expect(["budget_below_committed", "budget_check_failed"]).toContain(codes[0]);
    const figures = (await t.api.getBudget(budget.id)).figures;
    expect(figures.available).toBeGreaterThanOrEqual(0);
  });

  it("refuses to save a reservation made on a stale copy of a budget", async () => {
    const { budget } = await t.api.setup(1_000);
    const first = session("requester1");
    const second = session("requester2");
    const firstCopy = first.repositories.budgets.get(budget.id);
    const secondCopy = second.repositories.budgets.get(budget.id);

    firstCopy!.reserve(1, 600, t.clock.now());
    first.tracker.flush();
    secondCopy!.reserve(2, 600, t.clock.now());

    expect(() => second.tracker.flush()).toThrow(ConflictError);
    expect(() => second.tracker.flush()).toThrow(`Budget ${budget.id} was changed by someone else; reload it and try again.`);
    expect((await t.api.getBudget(budget.id)).figures.reserved).toBe(600);
  });

  it("raises the budget version with every reservation", async () => {
    const { departmentId, categoryId, budget } = await t.api.setup(1_000);
    const before = versionOf(budget.id) as number;
    await t.api.submitted(departmentId, [[categoryId, 1, 100]]);
    await t.api.submitted(departmentId, [[categoryId, 1, 100]]);
    expect(versionOf(budget.id)).toBe(before + 2);
  });
});
