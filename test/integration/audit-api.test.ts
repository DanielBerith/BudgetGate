import { afterAll, beforeAll, describe, expect, it } from "vitest";
import { created, ok, problem } from "./support/client.js";
import { startApp, StartTime, type TestApp } from "./support/harness.js";

describe("audit trail", () => {
  let t: TestApp;

  beforeAll(async () => {
    t = await startApp();
  });

  afterAll(async () => {
    await t.close();
  });

  const auditOf = async (entityType: string, id: number | string) =>
    (await t.client.getOk(`/api/audit?entityType=${entityType}&entityId=${id}&pageSize=100`)).items;
  const count = async (query: string) => (await t.client.getOk(`/api/audit?${query}`)).totalCount;

  it("records the creation of a department with the actor and time", async () => {
    const department = created(await t.client.as("admin1").post("/api/departments", { code: "AUD-1", name: "Audited" }));
    const [entry] = await auditOf("Department", department.id);
    expect(entry).toMatchObject({ action: "Created", actor: "admin1", occurredAt: StartTime.toISOString(), summary: "Department created" });
    expect(entry.changes).toMatchObject({ code: "AUD-1", name: "Audited", isActive: true });
  });

  it("records every status change of a requisition, newest first", async () => {
    const { departmentId, categoryId } = await t.api.setup();
    const approved = await t.api.approved(departmentId, [[categoryId, 1, 10]]);
    ok(await t.client.as("buyer1").post(`/api/requisitions/${approved.id}/order`));
    const entries = (await auditOf("Requisition", approved.id)).filter((e: any) => e.action === "Updated");
    expect(entries.map((e: any) => [e.actor, e.summary])).toEqual([
      ["buyer1", "Status changed from Approved to Ordered"],
      ["approver1", "Status changed from Submitted to Approved"],
      ["requester1", "Status changed from Draft to Submitted"],
    ]);
  });

  it("records lines, reservations and budget movements", async () => {
    const { departmentId, categoryId, budget } = await t.api.setup();
    const submitted = await t.api.submitted(departmentId, [[categoryId, 2, 10]]);
    expect(await count("entityType=RequisitionLine&action=Created")).toBeGreaterThan(0);
    const reservations = (await t.client.getOk("/api/audit?entityType=BudgetReservation")).items;
    expect(reservations[0].changes).toMatchObject({ requisitionId: submitted.id, budgetId: budget.id, amount: 20 });
    const budgetChange = (await auditOf("Budget", budget.id)).find((e: any) => e.action === "Updated");
    expect(budgetChange.changes.reserved).toEqual({ from: 0, to: 20 });
    const movements = (await t.client.getOk("/api/audit?entityType=BudgetMovement&action=Created&pageSize=100")).items;
    expect(movements.some((e: any) => e.changes.kind === "Reserved" && e.changes.requisitionId === submitted.id)).toBe(true);
  });

  it("records a removed line", async () => {
    const { departmentId, categoryId } = await t.api.setup();
    const draft = await t.api.draft(departmentId, [[categoryId, 1, 10], [categoryId, 1, 20]]);
    ok(await t.client.delete(`/api/requisitions/${draft.id}/lines/2`));
    const deleted = (await t.client.getOk("/api/audit?entityType=RequisitionLine&action=Deleted")).items;
    expect(deleted[0].changes).toMatchObject({ requisitionId: draft.id, lineNumber: 2, amount: 20 });
  });

  it("records anonymous when no actor is given", async () => {
    const category = created(await t.client.as(" ").post("/api/categories", { code: "ANON", name: "Anonymous" }));
    expect((await auditOf("Category", category.id))[0].actor).toBe("anonymous");
  });

  it("leaves no entries for refused requests", async () => {
    const { departmentId, categoryId } = await t.api.setup(10);
    const draft = await t.api.draft(departmentId, [[categoryId, 1, 20]]);
    const before = [await count("action=Created"), await count("action=Updated")];
    problem(await t.client.post(`/api/requisitions/${draft.id}/submit`), 422);
    problem(await t.client.post(`/api/requisitions/${draft.id}/approve`), 409);
    expect([await count("action=Created"), await count("action=Updated")]).toEqual(before);
  });

  it("filters by action, actor and dates", async () => {
    const category = await t.api.category();
    ok(await t.client.as("auditor2").put(`/api/categories/${category.id}`, { name: "Renamed" }));
    const updates = (await t.client.getOk("/api/audit?entityType=Category&action=Updated&actor=auditor2")).items;
    expect(updates.map((e: any) => [e.entityId, e.summary])).toEqual([[String(category.id), "Changed name"]]);
    expect((await t.client.getOk("/api/audit?from=2026-06-16")).items).toEqual([]);
    problem(await t.client.get("/api/audit?action=Renamed"), 400);
    problem(await t.client.get("/api/audit?from=2026-06-16&to=2026-06-15"), 400);
  });
});
