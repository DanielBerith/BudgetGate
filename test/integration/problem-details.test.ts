import { afterEach, beforeEach, describe, expect, it } from "vitest";
import { problem } from "./support/client.js";
import { startApp, type TestApp } from "./support/harness.js";

describe("problem details", () => {
  let t: TestApp;

  beforeEach(async () => {
    t = await startApp();
  });

  afterEach(() => t.close());

  it("answers 404 for an unknown route", async () => {
    expect(problem(await t.client.get("/api/suppliers"), 404).detail).toBe("No endpoint answers GET /api/suppliers.");
  });

  it("answers 400 for malformed JSON", async () => {
    expect(problem(await t.client.raw("POST", "/api/requisitions", '{ "title": '), 400).title).toBe("The request could not be read.");
  });

  it("answers 415 for a body that is not JSON", async () => {
    problem(await t.client.raw("POST", "/api/departments", "code=X", "application/x-www-form-urlencoded"), 415);
  });

  it("does not match a route with an id that is not a positive whole number", async () => {
    problem(await t.client.get("/api/budgets/abc"), 404);
    problem(await t.client.get("/api/budgets/0/movements"), 404);
    problem(await t.client.put("/api/requisitions/1/lines/1.5", {}), 404);
  });

  it("uses the standard shape for validation problems", async () => {
    const body = problem(await t.client.post("/api/requisitions", { title: "" }), 400);
    expect(body).toMatchObject({ status: 400, title: "One or more validation errors occurred." });
    expect(body.type).toContain("rfc9110");
    expect(Object.keys(body.errors)).toEqual(["departmentId", "title"]);
  });

  it("treats a body that is not an object as a validation problem", async () => {
    expect(problem(await t.client.raw("POST", "/api/budgets", "[1, 2]"), 400).errors.body).toEqual(["Must be an object."]);
  });

  it("uses 422 with a code for broken business rules", async () => {
    const { departmentId } = await t.api.setup();
    const empty = await t.api.draft(departmentId, []);
    const body = problem(await t.client.post(`/api/requisitions/${empty.id}/submit`), 422);
    expect(body).toMatchObject({ status: 422, title: "A business rule was broken.", code: "empty_requisition" });
    expect(body.type).toContain("rfc4918");
  });

  it("adds the budget check to a refused submission", async () => {
    const { departmentId, categoryId } = await t.api.setup(10);
    const draft = await t.api.draft(departmentId, [[categoryId, 1, 20]]);
    const body = problem(await t.client.post(`/api/requisitions/${draft.id}/submit`), 422);
    expect(Object.keys(body)).toEqual(["type", "title", "status", "detail", "code", "budgetCheck"]);
  });

  it("uses 409 with a code for invalid status transitions", async () => {
    const { departmentId, categoryId } = await t.api.setup();
    const draft = await t.api.draft(departmentId, [[categoryId, 1, 1]]);
    const body = problem(await t.client.post(`/api/requisitions/${draft.id}/order`), 409);
    expect(body).toMatchObject({ status: 409, code: "invalid_status_transition", detail: "Requisition cannot move from Draft to Ordered." });
  });
});
