import { afterAll, beforeAll, describe, expect, it } from "vitest";
import { created, fieldErrors, ok, problem } from "./support/client.js";
import { startApp, Year, type TestApp } from "./support/harness.js";

describe("departments and categories", () => {
  let t: TestApp;

  beforeAll(async () => {
    t = await startApp();
  });

  afterAll(async () => {
    await t.close();
  });

  it("creates a department with its code in upper case", async () => {
    const response = await t.client.post("/api/departments", { code: " hr-1 ", name: "  People  " });
    const department = created(response);
    expect(department).toMatchObject({ code: "HR-1", name: "People", isActive: true });
    expect(response.location).toBe(`/api/departments/${department.id}`);
    expect(await t.client.getOk(`/api/departments/${department.id}`)).toEqual(department);
  });

  it("refuses a code that is already in use, whatever its case", async () => {
    created(await t.client.post("/api/categories", { code: "DUP", name: "First" }));
    const body = problem(await t.client.post("/api/categories", { code: "dup", name: "Second" }), 409);
    expect(body.detail).toBe("Category code DUP is already in use.");
  });

  it("checks the fields", async () => {
    const body = problem(await t.client.post("/api/departments", { code: "A B", name: "x".repeat(101) }), 400);
    expect(fieldErrors(body, "code")).toEqual(["Can only contain letters, digits and dashes."]);
    expect(fieldErrors(body, "name")).toEqual(["Must be at most 100 characters."]);
    const missing = problem(await t.client.post("/api/categories", {}), 400);
    expect(fieldErrors(missing, "code")).toEqual(["Required."]);
    expect(fieldErrors(missing, "name")).toEqual(["Required."]);
  });

  it("renames an item and keeps its code", async () => {
    const category = await t.api.category();
    const renamed = ok(await t.client.put(`/api/categories/${category.id}`, { name: "Renamed" }));
    expect(renamed).toMatchObject({ code: category.code, name: "Renamed" });
    problem(await t.client.put(`/api/categories/${category.id}`, { name: " " }), 400);
  });

  it("switches an item off and on again", async () => {
    const category = await t.api.category();
    expect(ok(await t.client.post(`/api/categories/${category.id}/deactivate`)).isActive).toBe(false);
    const again = problem(await t.client.post(`/api/categories/${category.id}/deactivate`), 422);
    expect(again.code).toBe("category_already_inactive");
    expect(ok(await t.client.post(`/api/categories/${category.id}/activate`)).isActive).toBe(true);
    const active = problem(await t.client.post(`/api/categories/${category.id}/activate`), 422);
    expect(active).toMatchObject({ code: "category_already_active", detail: `Category ${category.code} is already active.` });
  });

  it("keeps a department active while requisitions hold its budget", async () => {
    const { departmentId, categoryId } = await t.api.setup();
    const requisition = await t.api.submitted(departmentId, [[categoryId, 1, 100]]);
    const body = problem(await t.client.post(`/api/departments/${departmentId}/deactivate`), 422);
    expect(body.code).toBe("department_has_open_requisitions");
    expect(body.detail).toContain("has 1 requisition holding budget");

    ok(await t.client.post(`/api/requisitions/${requisition.id}/cancel`, { reason: "No longer needed" }));
    expect(ok(await t.client.post(`/api/departments/${departmentId}/deactivate`)).isActive).toBe(false);
  });

  it("lets a department with only drafts be deactivated, and then refuses to submit them", async () => {
    const { departmentId, categoryId } = await t.api.setup();
    const draft = await t.api.draft(departmentId, [[categoryId, 1, 100]]);
    ok(await t.client.post(`/api/departments/${departmentId}/deactivate`));
    const body = problem(await t.client.post(`/api/requisitions/${draft.id}/submit`), 422);
    expect(body.code).toBe("department_inactive");
  });

  it("refuses inactive items for new budgets, requisitions and lines", async () => {
    const department = await t.api.department();
    const category = await t.api.category();
    ok(await t.client.post(`/api/categories/${category.id}/deactivate`));
    const budget = problem(await t.client.post("/api/budgets", { departmentId: department.id, categoryId: category.id, financialYear: Year, amount: 100 }), 422);
    expect(budget.code).toBe("category_inactive");

    const { departmentId, categoryId } = await t.api.setup();
    const line = problem(
      await t.client.post("/api/requisitions", {
        departmentId,
        title: "With inactive line",
        lines: [{ categoryId: category.id, description: "Item", quantity: 1, unitPrice: 10 }],
      }),
      422,
    );
    expect(line.detail).toBe(`Category ${category.code} is inactive.`);

    ok(await t.client.post(`/api/departments/${departmentId}/deactivate`));
    const requisition = problem(await t.client.post("/api/requisitions", { departmentId, title: "Too late", lines: [] }), 422);
    expect(requisition.code).toBe("department_inactive");
    problem(await t.client.post("/api/budgets", { departmentId, categoryId, financialYear: Year + 1, amount: 100 }), 422);
  });

  it("returns 404 for unknown items", async () => {
    problem(await t.client.get("/api/departments/9999"), 404);
    problem(await t.client.post("/api/categories/9999/deactivate"), 404);
    problem(await t.client.post("/api/budgets", { departmentId: 9999, categoryId: 9999, financialYear: Year, amount: 1 }), 404);
  });

  it("lists by code with search, active filter and paging", async () => {
    const t2 = await startApp({ seed: true });
    try {
      const search = await t2.client.getOk("/api/departments?search=tech");
      expect(search.items.map((d: any) => d.code)).toEqual(["IT"]);
      const inactive = await t2.client.getOk("/api/categories?isActive=false");
      expect(inactive.items.map((c: any) => c.code)).toEqual(["FURN"]);
      const page = await t2.client.getOk("/api/categories?page=2&pageSize=2");
      expect(page).toMatchObject({ page: 2, pageSize: 2, totalCount: 5, totalPages: 3, hasPreviousPage: true, hasNextPage: true });
      expect(page.items.map((c: any) => c.code)).toEqual(["SUPPLIES", "TRAINING"]);
      const literal = await t2.client.getOk("/api/departments?search=%25");
      expect(literal.totalCount).toBe(0);
      const bad = problem(await t2.client.get("/api/departments?isActive=maybe&pageSize=101"), 400);
      expect(fieldErrors(bad, "isActive")).toEqual(["Must be true or false."]);
      expect(fieldErrors(bad, "pageSize")).toEqual(["Must be between 1 and 100."]);
    } finally {
      await t2.close();
    }
  });
});
