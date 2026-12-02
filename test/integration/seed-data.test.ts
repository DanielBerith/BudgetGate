import { afterAll, beforeAll, describe, expect, it } from "vitest";
import { startApp, Year, type TestApp } from "./support/harness.js";

describe("seed data", () => {
  let t: TestApp;

  beforeAll(async () => {
    t = await startApp({ seed: true });
  });

  afterAll(async () => {
    await t.close();
  });

  it("has five departments and five categories, one of each inactive", async () => {
    const departments = await t.client.getOk("/api/departments");
    const categories = await t.client.getOk("/api/categories");
    expect(departments.items.map((d: any) => d.code)).toEqual(["ARC", "FAC", "IT", "MKT", "OPS"]);
    expect(departments.items.filter((d: any) => !d.isActive).map((d: any) => d.code)).toEqual(["ARC"]);
    expect(categories.items.filter((c: any) => !c.isActive).map((c: any) => c.code)).toEqual(["FURN"]);
  });

  it("has budgets for this year and next, two past their warning threshold", async () => {
    const thisYear = await t.client.getOk(`/api/budgets?financialYear=${Year}`);
    const nextYear = await t.client.getOk(`/api/budgets?financialYear=${Year + 1}`);
    const reached = await t.client.getOk("/api/budgets?thresholdReached=true");
    expect(thisYear.totalCount).toBe(8);
    expect(nextYear.totalCount).toBe(1);
    expect(reached.items.map((b: any) => `${b.departmentCode}/${b.categoryCode}`).sort()).toEqual(["IT/EQUIP", "MKT/TRAVEL"]);
  });

  it("uses the ids the README gives", async () => {
    const budget = await t.client.getOk("/api/budgets/5");
    expect([budget.departmentCode, budget.categoryCode]).toEqual(["IT", "EQUIP"]);
    expect((await t.client.getOk("/api/requisitions/1")).status).toBe("Ordered");
    expect((await t.client.getOk("/api/requisitions/3")).status).toBe("Submitted");
    expect((await t.client.getOk("/api/requisitions/5/budget-check")).passes).toBe(false);
    expect((await t.client.getOk("/api/requisitions/8/budget-check")).passes).toBe(true);
  });

  it("has requisitions in every status", async () => {
    const list = await t.client.getOk("/api/requisitions?pageSize=100");
    const byStatus = (status: string) => list.items.filter((r: any) => r.status === status).map((r: any) => r.title);
    expect(byStatus("Ordered")).toEqual(["Trade fair travel", "Laptops for new starters"]);
    expect(byStatus("Approved")).toEqual(["Printer paper and toner"]);
    expect(byStatus("Submitted")).toEqual(["Replacement laptops", "Server replacement"]);
    expect(byStatus("Rejected")).toEqual(["Conference trip"]);
    expect(byStatus("Cancelled")).toEqual(["Certification course"]);
    expect(byStatus("Draft")).toHaveLength(4);
  });

  it("has a cancelled requisition that was approved first", async () => {
    const course = await t.client.getOk("/api/requisitions/7");
    expect(course.approvedBy).toBe("approver1");
    expect(course.cancellationReason).toBe("Course postponed by the provider");
  });

  it("has drafts that fail the check for each reason, and one that passes", async () => {
    const overBudget = await t.client.getOk("/api/requisitions/5/budget-check");
    expect(overBudget.lines[0]).toMatchObject({ categoryCode: "TRAVEL", requested: 2000, available: 1200, shortfall: 800 });
    const noBudget = await t.client.getOk("/api/requisitions/9/budget-check");
    expect(noBudget.lines[0]).toMatchObject({ categoryCode: "TRAVEL", hasBudget: false, shortfall: 300 });
    const chairs = await t.client.getOk("/api/requisitions/10");
    expect(chairs.lines[0].categoryCode).toBe("FURN");
  });

  it("has a submitted requisition for next year holding next year's budget", async () => {
    const nextYear = await t.client.getOk("/api/requisitions/11");
    expect(nextYear).toMatchObject({ financialYear: Year + 1, status: "Submitted", total: 14_000 });
    const budget = await t.client.getOk("/api/budgets/9");
    expect(budget.figures).toMatchObject({ amount: 55_000, reserved: 14_000, available: 41_000 });
  });

  it("reports the status of the year", async () => {
    const status = await t.client.getOk("/api/budgets/status");
    expect(status).toMatchObject({ financialYear: Year, label: "2026/27", startDate: "2026-04-01", endDate: "2027-03-31" });
    expect(status.totals).toMatchObject({ amount: 172_000, reserved: 65_390, spent: 11_150 });
  });
});
