import { afterAll, beforeAll, describe, expect, it } from "vitest";
import { created, fieldErrors, ok, problem } from "./support/client.js";
import { startApp, Year, type TestApp } from "./support/harness.js";

describe("budgets", () => {
  let t: TestApp;

  beforeAll(async () => {
    t = await startApp();
  });

  afterAll(async () => {
    await t.close();
  });

  it("creates a budget with its figures and the default threshold", async () => {
    const department = await t.api.department();
    const category = await t.api.category();
    const response = await t.client.post("/api/budgets", { departmentId: department.id, categoryId: category.id, financialYear: Year, amount: 1234.5 });
    const budget = created(response);
    expect(response.location).toBe(`/api/budgets/${budget.id}`);
    expect(budget).toMatchObject({
      financialYear: Year,
      financialYearLabel: "2026/27",
      departmentCode: department.code,
      categoryName: category.name,
      figures: { amount: 1234.5, reserved: 0, spent: 0, available: 1234.5, percentUsed: 0 },
      warningThresholdPercent: 80,
      thresholdReached: false,
    });
    expect(await t.api.getBudget(budget.id)).toEqual(budget);
  });

  it("allows a budget for next year but not for last year or the year after next", async () => {
    const department = await t.api.department();
    const category = await t.api.category();
    created(await t.client.post("/api/budgets", { departmentId: department.id, categoryId: category.id, financialYear: Year + 1, amount: 0 }));
    for (const year of [Year - 1, Year + 2]) {
      const body = problem(await t.client.post("/api/budgets", { departmentId: department.id, categoryId: category.id, financialYear: year, amount: 10 }), 400);
      expect(fieldErrors(body, "financialYear")).toEqual([`Must be between ${Year} and ${Year + 1}.`]);
    }
  });

  it("refuses a second budget for the same department, category and year", async () => {
    const { departmentId, categoryId } = await t.api.setup();
    const body = problem(await t.client.post("/api/budgets", { departmentId, categoryId, financialYear: Year, amount: 5 }), 409);
    expect(body.detail).toMatch(/^A budget for D\w+ \/ C\w+ in 2026\/27 already exists\.$/);
  });

  it("checks the amount and the threshold", async () => {
    const body = problem(
      await t.client.post("/api/budgets", { departmentId: 0, categoryId: "x", financialYear: Year, amount: 1_000_000_000.01, warningThresholdPercent: 101 }),
      400,
    );
    expect(fieldErrors(body, "departmentId")).toEqual(["Must be a positive number."]);
    expect(fieldErrors(body, "categoryId")).toEqual(["Must be a number."]);
    expect(fieldErrors(body, "amount")).toEqual(["Must be at most 1000000000."]);
    expect(fieldErrors(body, "warningThresholdPercent")).toEqual(["Must be between 1 and 100."]);
    const decimals = problem(await t.client.post("/api/budgets", { departmentId: 1, categoryId: 1, financialYear: Year, amount: 1.005 }), 400);
    expect(fieldErrors(decimals, "amount")).toEqual(["Can have at most 2 decimals."]);
    const negative = problem(await t.client.post("/api/budgets", { departmentId: 1, categoryId: 1, amount: -1 }), 400);
    expect(fieldErrors(negative, "amount")).toEqual(["Must be at least 0."]);
    expect(fieldErrors(negative, "financialYear")).toEqual(["Required."]);
  });

  it("revises the amount and the threshold, recording the change", async () => {
    const { budget } = await t.api.setup(1_000);
    const raised = ok(await t.client.put(`/api/budgets/${budget.id}`, { amount: 1_500, warningThresholdPercent: 70 }));
    expect(raised.figures.amount).toBe(1_500);
    expect(raised.warningThresholdPercent).toBe(70);
    const lowered = ok(await t.client.put(`/api/budgets/${budget.id}`, { amount: 900 }));
    expect(lowered.warningThresholdPercent).toBe(70);
    const movements = await t.client.getOk(`/api/budgets/${budget.id}/movements`);
    expect(movements.items.map((m: any) => [m.kind, m.amount, m.description])).toEqual([
      ["Allocated", 1_000, "Budget allocated"],
      ["Revised", 500, "Budget increased"],
      ["Revised", -600, "Budget reduced"],
    ]);
  });

  it("never revises below the money already committed", async () => {
    const { departmentId, categoryId, budget } = await t.api.setup(1_000);
    await t.api.submitted(departmentId, [[categoryId, 4, 100]]);
    const body = problem(await t.client.put(`/api/budgets/${budget.id}`, { amount: 399.99 }), 422);
    expect(body).toMatchObject({ code: "budget_below_committed", detail: "The budget cannot be set to 399.99; 400.00 is already reserved or spent." });
    expect(ok(await t.client.put(`/api/budgets/${budget.id}`, { amount: 400 })).figures.available).toBe(0);
  });

  it("refuses to revise a budget once its year has ended", async () => {
    const later = await startApp();
    try {
      const { budget } = await later.api.setup(1_000);
      later.clock.set(new Date("2027-04-01T08:00:00Z"));
      const body = problem(await later.client.put(`/api/budgets/${budget.id}`, { amount: 2_000 }), 422);
      expect(body).toMatchObject({ code: "financial_year_ended", detail: "Financial year 2026 has ended; its budgets can no longer be changed." });
    } finally {
      await later.close();
    }
  });

  it("keeps a ledger of every movement with the figures it left", async () => {
    const { departmentId, categoryId, budget } = await t.api.setup(1_000);
    const ordered = await t.api.approved(departmentId, [[categoryId, 1, 300]]);
    ok(await t.client.as("buyer1").post(`/api/requisitions/${ordered.id}/order`));
    const rejected = await t.api.submitted(departmentId, [[categoryId, 2, 100]]);
    ok(await t.client.as("approver1").post(`/api/requisitions/${rejected.id}/reject`, { reason: "Too early" }));

    const movements = await t.client.getOk(`/api/budgets/${budget.id}/movements`);
    expect(movements.items.map((m: any) => [m.kind, m.amount, m.after.reserved, m.after.spent, m.after.available])).toEqual([
      ["Allocated", 1_000, 0, 0, 1_000],
      ["Reserved", 300, 300, 0, 700],
      ["Spent", 300, 0, 300, 700],
      ["Reserved", 200, 200, 300, 500],
      ["Released", 200, 0, 300, 700],
    ]);
    expect(movements.items[4].description).toBe(`Released: requisition ${rejected.id} rejected`);

    const released = await t.client.getOk(`/api/budgets/${budget.id}/movements?kind=released`);
    expect(released.items.map((m: any) => m.requisitionId)).toEqual([rejected.id]);
    const forOrder = await t.client.getOk(`/api/budgets/${budget.id}/movements?requisitionId=${ordered.id}`);
    expect(forOrder.items.map((m: any) => m.kind)).toEqual(["Reserved", "Spent"]);
    const page = await t.client.getOk(`/api/budgets/${budget.id}/movements?page=2&pageSize=2`);
    expect(page.items.map((m: any) => m.kind)).toEqual(["Spent", "Reserved"]);
    const bad = problem(await t.client.get(`/api/budgets/${budget.id}/movements?kind=Moved`), 400);
    expect(fieldErrors(bad, "kind")).toEqual(["Must be one of: Allocated, Revised, Reserved, Released, Spent."]);
    problem(await t.client.get("/api/budgets/9999/movements"), 404);
  });

  it("lists budgets by year, department and code, with filters", async () => {
    const s = await startApp({ seed: true });
    try {
      const all = await s.client.getOk("/api/budgets");
      expect(all.items.map((b: any) => `${b.financialYear} ${b.departmentCode}/${b.categoryCode}`)).toEqual([
        "2027 OPS/EQUIP",
        "2026 FAC/SUPPLIES",
        "2026 IT/EQUIP",
        "2026 IT/TRAINING",
        "2026 MKT/TRAVEL",
        "2026 OPS/EQUIP",
        "2026 OPS/FURN",
        "2026 OPS/SUPPLIES",
        "2026 OPS/TRAVEL",
      ]);
      const ops = await s.client.getOk("/api/budgets?departmentId=1&financialYear=2026");
      expect(ops.totalCount).toBe(4);
      const equipment = await s.client.getOk("/api/budgets?categoryId=1");
      expect(equipment.items.map((b: any) => b.id)).toEqual([9, 5, 1]);
      const quiet = await s.client.getOk("/api/budgets?thresholdReached=false&pageSize=3");
      expect(quiet).toMatchObject({ totalCount: 7, totalPages: 3, hasNextPage: true });
      const bad = problem(await s.client.get("/api/budgets?financialYear=1999&departmentId=-1"), 400);
      expect(fieldErrors(bad, "financialYear")).toEqual(["Must be between 2000 and 2100."]);
      expect(fieldErrors(bad, "departmentId")).toEqual(["Must be a positive number."]);
    } finally {
      await s.close();
    }
  });
});

describe("budget status", () => {
  let t: TestApp;

  beforeAll(async () => {
    t = await startApp({ seed: true });
  });

  afterAll(async () => {
    await t.close();
  });

  it("gives the figures per department and category, in code order", async () => {
    const status = await t.client.getOk("/api/budgets/status");
    expect(status.departments.map((d: any) => d.departmentCode)).toEqual(["FAC", "IT", "MKT", "OPS"]);
    const it_ = status.departments[1];
    expect(it_.categories.map((c: any) => c.categoryCode)).toEqual(["EQUIP", "TRAINING"]);
    expect(it_.categories[0]).toMatchObject({
      budgetId: 5,
      figures: { amount: 80_000, reserved: 64_000, spent: 0, available: 16_000, percentUsed: 80 },
      warningThresholdPercent: 80,
      thresholdReached: true,
    });
    expect(it_.totals).toMatchObject({ amount: 90_000, reserved: 64_000, available: 26_000, percentUsed: 71.1 });
    const ops = status.departments[3];
    expect(ops.totals).toMatchObject({ amount: 71_000, reserved: 1_390, spent: 4_350, available: 65_260 });
  });

  it("says how much of the year has passed", async () => {
    const status = await t.client.getOk("/api/budgets/status");
    expect(status.yearElapsedPercent).toBe(20.8);
    const next = await t.client.getOk("/api/budgets/status?financialYear=2027");
    expect(next).toMatchObject({ label: "2027/28", yearElapsedPercent: 0, totals: { amount: 55_000, reserved: 14_000 } });
    const past = await t.client.getOk("/api/budgets/status?financialYear=2025");
    expect(past).toMatchObject({ yearElapsedPercent: 100, departments: [], totals: { amount: 0, percentUsed: 0 } });
  });

  it("can be limited to one department", async () => {
    const status = await t.client.getOk("/api/budgets/status?departmentId=3");
    expect(status.departments).toHaveLength(1);
    expect(status.totals).toMatchObject({ amount: 8_000, spent: 6_800, percentUsed: 85 });
    problem(await t.client.get("/api/budgets/status?departmentId=abc"), 400);
  });

  it("follows the configured start month", async () => {
    const calendarYear = await startApp({ startMonth: 1 });
    try {
      const status = await calendarYear.client.getOk("/api/budgets/status");
      expect(status).toMatchObject({ financialYear: 2026, label: "2026", startDate: "2026-01-01", endDate: "2026-12-31" });
    } finally {
      await calendarYear.close();
    }
  });
});
