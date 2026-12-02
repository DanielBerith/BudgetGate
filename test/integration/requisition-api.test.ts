import { afterAll, beforeAll, describe, expect, it } from "vitest";
import { created, fieldErrors, ok, problem } from "./support/client.js";
import { startApp, Today, Year, type TestApp } from "./support/harness.js";

describe("requisitions", () => {
  let t: TestApp;
  let departmentId: number;
  let categoryId: number;

  beforeAll(async () => {
    t = await startApp();
    ({ departmentId, categoryId } = await t.api.setup(100_000));
  });

  afterAll(async () => {
    await t.close();
  });

  it("creates a draft with its lines for the current year", async () => {
    const response = await t.client.post("/api/requisitions", {
      departmentId,
      title: "  Monitors  ",
      justification: "Second screens",
      neededBy: "2026-07-01",
      lines: [
        { categoryId, description: "Monitor", quantity: 3, unitPrice: 189.99 },
        { categoryId, description: "Cable", quantity: 2.5, unitPrice: 3.33 },
      ],
    });
    const requisition = created(response);
    expect(response.location).toBe(`/api/requisitions/${requisition.id}`);
    expect(requisition).toMatchObject({
      financialYear: Year,
      financialYearLabel: "2026/27",
      title: "Monitors",
      justification: "Second screens",
      neededBy: "2026-07-01",
      status: "Draft",
      allowedTransitions: ["Submitted", "Cancelled"],
      total: 578.3,
      requestedBy: "requester1",
      reservations: [],
      submittedBy: null,
    });
    expect(requisition.lines.map((l: any) => [l.lineNumber, l.amount])).toEqual([
      [1, 569.97],
      [2, 8.33],
    ]);
    expect(await t.client.getOk(`/api/requisitions/${requisition.id}`)).toEqual(requisition);
  });

  it("can be raised for next year, but not for any other", async () => {
    const next = created(await t.client.post("/api/requisitions", { departmentId, financialYear: Year + 1, title: "Next year" }));
    expect(next).toMatchObject({ financialYear: Year + 1, financialYearLabel: "2027/28", lines: [], total: 0 });
    const body = problem(await t.client.post("/api/requisitions", { departmentId, financialYear: Year - 1, title: "Last year" }), 400);
    expect(fieldErrors(body, "financialYear")).toEqual([`Must be between ${Year} and ${Year + 1}.`]);
  });

  it("checks the fields of the requisition and of every line", async () => {
    const body = problem(
      await t.client.post("/api/requisitions", {
        departmentId,
        title: "",
        justification: "x".repeat(1001),
        neededBy: "2026-06-14",
        lines: [
          { categoryId, description: "Fine", quantity: 1, unitPrice: 1 },
          { categoryId: 0, description: "", quantity: 0, unitPrice: 1.234 },
          { categoryId, description: "Big", quantity: 1_000_001, unitPrice: 100_000_001 },
        ],
      }),
      400,
    );
    expect(body.errors).toEqual({
      title: ["Required."],
      justification: ["Must be at most 1000 characters."],
      neededBy: [`Must be on or after ${Today}.`],
      "lines[1].categoryId": ["Must be a positive number."],
      "lines[1].description": ["Required."],
      "lines[1].quantity": ["Must be greater than 0."],
      "lines[1].unitPrice": ["Can have at most 2 decimals."],
      "lines[2].quantity": ["Must be at most 1000000."],
      "lines[2].unitPrice": ["Must be at most 100000000."],
    });
    const tooMany = Array.from({ length: 101 }, () => ({ categoryId, description: "Item", quantity: 1, unitPrice: 1 }));
    const lines = problem(await t.client.post("/api/requisitions", { departmentId, title: "Many", lines: tooMany }), 400);
    expect(fieldErrors(lines, "lines")).toEqual(["Can have at most 100 items."]);
    const dates = problem(await t.client.post("/api/requisitions", { departmentId, title: "Date", neededBy: "15/06/2026" }), 400);
    expect(fieldErrors(dates, "neededBy")).toEqual(["Must be a date in the form yyyy-mm-dd."]);
  });

  it("refuses a line whose amount rounds to zero", async () => {
    const body = problem(
      await t.client.post("/api/requisitions", { departmentId, title: "Tiny", lines: [{ categoryId, description: "Screw", quantity: 0.01, unitPrice: 0.01 }] }),
      422,
    );
    expect(body).toMatchObject({ code: "invalid_amount", detail: "The line amount rounds to zero; increase the quantity or the unit price." });
  });

  it("updates the details of a draft", async () => {
    const draft = await t.api.draft(departmentId, [[categoryId, 1, 10]]);
    const updated = ok(await t.client.put(`/api/requisitions/${draft.id}`, { title: "New title", justification: " ", neededBy: null }));
    expect(updated).toMatchObject({ title: "New title", justification: null, neededBy: null, total: 10 });
    const body = problem(await t.client.put(`/api/requisitions/${draft.id}`, {}), 400);
    expect(fieldErrors(body, "title")).toEqual(["Required."]);
  });

  it("adds, changes and removes lines, keeping the line numbers", async () => {
    const draft = await t.api.draft(departmentId, [[categoryId, 1, 10]]);
    const other = await t.api.category();
    created(await t.client.post(`/api/requisitions/${draft.id}/lines`, { categoryId, description: "Second", quantity: 2, unitPrice: 5 }));
    const third = created(await t.client.post(`/api/requisitions/${draft.id}/lines`, { categoryId: other.id, description: "Third", quantity: 1, unitPrice: 7.5 }));
    expect(third.lines.map((l: any) => l.lineNumber)).toEqual([1, 2, 3]);
    expect(third.total).toBe(27.5);

    const changed = ok(await t.client.put(`/api/requisitions/${draft.id}/lines/2`, { categoryId, description: "Second, more", quantity: 4, unitPrice: 5 }));
    expect(changed.lines[1]).toMatchObject({ lineNumber: 2, description: "Second, more", amount: 20 });
    expect(changed.total).toBe(37.5);

    const removed = ok(await t.client.delete(`/api/requisitions/${draft.id}/lines/1`));
    expect(removed.lines.map((l: any) => l.lineNumber)).toEqual([2, 3]);
    const added = created(await t.client.post(`/api/requisitions/${draft.id}/lines`, { categoryId, description: "Fourth", quantity: 1, unitPrice: 1 }));
    expect(added.lines.map((l: any) => l.lineNumber)).toEqual([2, 3, 4]);

    const missing = problem(await t.client.delete(`/api/requisitions/${draft.id}/lines/1`), 404);
    expect(missing.detail).toBe("Requisition line 1 was not found.");
    const invalid = problem(await t.client.post(`/api/requisitions/${draft.id}/lines`, { categoryId, description: "No price", quantity: 1 }), 400);
    expect(fieldErrors(invalid, "unitPrice")).toEqual(["Required."]);
  });

  it("only lets drafts be changed", async () => {
    const submitted = await t.api.submitted(departmentId, [[categoryId, 1, 10]]);
    for (const response of [
      await t.client.put(`/api/requisitions/${submitted.id}`, { title: "Too late" }),
      await t.client.post(`/api/requisitions/${submitted.id}/lines`, { categoryId, description: "Extra", quantity: 1, unitPrice: 1 }),
      await t.client.put(`/api/requisitions/${submitted.id}/lines/1`, { categoryId, description: "Change", quantity: 1, unitPrice: 1 }),
      await t.client.delete(`/api/requisitions/${submitted.id}/lines/1`),
    ]) {
      const body = problem(response, 422);
      expect(body).toMatchObject({ code: "requisition_not_draft", detail: `Requisition ${submitted.id} is Submitted; only drafts can be changed.` });
    }
  });

  it("refuses more than 100 lines on a draft", async () => {
    const many = Array.from({ length: 100 }, (_, i) => ({ categoryId, description: `Item ${i + 1}`, quantity: 1, unitPrice: 1 }));
    const draft = created(await t.client.post("/api/requisitions", { departmentId, title: "Full", lines: many }));
    expect(draft.lines).toHaveLength(100);
    const body = problem(await t.client.post(`/api/requisitions/${draft.id}/lines`, { categoryId, description: "One more", quantity: 1, unitPrice: 1 }), 422);
    expect(body.code).toBe("too_many_lines");
  });

  it("returns 404 for unknown requisitions and routes", async () => {
    problem(await t.client.get("/api/requisitions/9999"), 404);
    problem(await t.client.post("/api/requisitions/9999/submit"), 404);
    problem(await t.client.get("/api/requisitions/abc"), 404);
    problem(await t.client.delete(`/api/requisitions/1/lines/0`), 404);
  });
});

describe("requisition list", () => {
  let t: TestApp;

  beforeAll(async () => {
    t = await startApp({ seed: true });
  });

  afterAll(async () => {
    await t.close();
  });

  const ids = async (query: string) => (await t.client.getOk(`/api/requisitions${query}`)).items.map((r: any) => r.id);

  it("lists the newest first with a summary of each", async () => {
    const list = await t.client.getOk("/api/requisitions?pageSize=3");
    expect(list).toMatchObject({ totalCount: 11, totalPages: 4, hasNextPage: true });
    expect(list.items[0]).toMatchObject({ id: 11, departmentCode: "OPS", financialYear: 2027, status: "Submitted", total: 14_000, lineCount: 1 });
    expect(list.items.map((r: any) => r.id)).toEqual([11, 10, 9]);
  });

  it("filters by department, status, year and requester", async () => {
    expect(await ids("?departmentId=2")).toEqual([7, 3]);
    expect(await ids("?status=draft")).toEqual([10, 9, 8, 5]);
    expect(await ids("?financialYear=2027")).toEqual([11]);
    expect(await ids("?requestedBy=REQUESTER4")).toEqual([9, 8]);
    expect(await ids("?status=Ordered&departmentId=1")).toEqual([1]);
  });

  it("searches titles and filters by total", async () => {
    expect(await ids("?search=travel")).toEqual([9, 5, 4]);
    expect(await ids("?minTotal=6800&maxTotal=14000")).toEqual([11, 4]);
    expect(await ids("?maxTotal=450")).toEqual([9, 8]);
  });

  it("filters by the day of creation", async () => {
    expect(await ids(`?createdFrom=${Today}&createdTo=${Today}&pageSize=1`)).toEqual([11]);
    expect(await ids("?createdFrom=2026-06-16")).toEqual([]);
    expect(await ids("?createdTo=2026-06-14")).toEqual([]);
  });

  it("checks the filters", async () => {
    const body = problem(await t.client.get("/api/requisitions?status=Open&financialYear=20xx&minTotal=-1&createdFrom=2026-13-01"), 400);
    expect(fieldErrors(body, "status")).toEqual(["Must be one of: Draft, Submitted, Approved, Ordered, Rejected, Cancelled."]);
    expect(fieldErrors(body, "financialYear")).toEqual(["Must be a number."]);
    expect(fieldErrors(body, "minTotal")).toEqual(["Must be at least 0."]);
    expect(fieldErrors(body, "createdFrom")).toEqual(["Must be a date in the form yyyy-mm-dd."]);
    const ranges = problem(await t.client.get("/api/requisitions?createdFrom=2026-06-10&createdTo=2026-06-01&minTotal=10&maxTotal=5"), 400);
    expect(fieldErrors(ranges, "createdTo")).toEqual(["Must be on or after createdFrom."]);
    expect(fieldErrors(ranges, "maxTotal")).toEqual(["Must be at least minTotal."]);
  });
});
