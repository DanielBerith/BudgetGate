import { buildApp, type App } from "../../../src/api/app.js";
import { FinancialYearCalendar } from "../../../src/domain/budgets/financial-year-calendar.js";
import type { DateOnly } from "../../../src/domain/common/dates.js";
import { applyMigrations, openDatabase, type AppDatabase } from "../../../src/infrastructure/persistence/database.js";
import { seedSampleData } from "../../../src/infrastructure/seeding/sample-data.js";
import { ManualClock } from "../../../src/infrastructure/time/clocks.js";
import { created, EventRecorder, ok, TestClient, uniqueCode } from "./client.js";

/** In financial year 2026 (2026/27) with the default April start. */
export const StartTime = new Date("2026-06-15T09:00:00Z");
export const Today: DateOnly = "2026-06-15";
export const Year = 2026;

export interface TestApp {
  app: App;
  database: AppDatabase;
  clock: ManualClock;
  client: TestClient;
  api: BudgetApi;
  events: EventRecorder;
  close(): Promise<void>;
}

export async function startApp(options: { seed?: boolean; actor?: string; startMonth?: number } = {}): Promise<TestApp> {
  const database = openDatabase(":memory:");
  applyMigrations(database);
  const clock = new ManualClock(StartTime);
  const calendar = new FinancialYearCalendar(options.startMonth ?? 4);
  const app = buildApp({ database, clock, calendar });
  const events = new EventRecorder();
  for (const type of ["BudgetThresholdReached", "RequisitionApproved"]) {
    app.events.register(type, events.handle);
  }
  if (options.seed) {
    await seedSampleData(app.services, clock, calendar);
  }
  await app.server.ready();
  const client = new TestClient(app.server, options.actor ?? "requester1");
  return { app, database, clock, client, api: new BudgetApi(client), events, close: () => app.server.close() };
}

export type LineInput = [categoryId: number, quantity: number, unitPrice: number];

export class BudgetApi {
  readonly client: TestClient;

  constructor(client: TestClient) {
    this.client = client;
  }

  async department(): Promise<any> {
    const code = uniqueCode("D");
    return created(await this.client.post("/api/departments", { code, name: `Department ${code}` }));
  }

  async category(): Promise<any> {
    const code = uniqueCode("C");
    return created(await this.client.post("/api/categories", { code, name: `Category ${code}` }));
  }

  async budget(departmentId: number, categoryId: number, amount: number, extra: Record<string, unknown> = {}): Promise<any> {
    return created(await this.client.post("/api/budgets", { departmentId, categoryId, financialYear: Year, amount, ...extra }));
  }

  async setup(amount = 10_000, extra: Record<string, unknown> = {}): Promise<{ departmentId: number; categoryId: number; budget: any }> {
    const department = await this.department();
    const category = await this.category();
    return { departmentId: department.id, categoryId: category.id, budget: await this.budget(department.id, category.id, amount, extra) };
  }

  async draft(departmentId: number, lines: LineInput[], extra: Record<string, unknown> = {}): Promise<any> {
    return created(
      await this.client.post("/api/requisitions", {
        departmentId,
        title: "Sample requisition",
        lines: lines.map(([categoryId, quantity, unitPrice]) => ({ categoryId, description: "Sample item", quantity, unitPrice })),
        ...extra,
      }),
    );
  }

  async submitted(departmentId: number, lines: LineInput[]): Promise<any> {
    const draft = await this.draft(departmentId, lines);
    return ok(await this.client.post(`/api/requisitions/${draft.id}/submit`));
  }

  async approved(departmentId: number, lines: LineInput[]): Promise<any> {
    const requisition = await this.submitted(departmentId, lines);
    return ok(await this.client.as("approver1").post(`/api/requisitions/${requisition.id}/approve`, { comment: "Fine" }));
  }

  async getBudget(id: number): Promise<any> {
    return ok(await this.client.get(`/api/budgets/${id}`));
  }
}
