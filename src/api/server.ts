import { FinancialYearCalendar } from "../domain/budgets/financial-year-calendar.js";
import { applyMigrations, openDatabase } from "../infrastructure/persistence/database.js";
import { seedSampleData } from "../infrastructure/seeding/sample-data.js";
import { SystemClock } from "../infrastructure/time/clocks.js";
import { buildApp } from "./app.js";
import { readBoolean, readInteger, readText } from "./settings.js";

const env = process.env;
const port = readInteger(env, "PORT", 5083, 1, 65535);
const host = readText(env, "HOST", "127.0.0.1");
const databasePath = readText(env, "DATABASE_PATH", "budgetgate.db");
const seed = readBoolean(env, "SEED_SAMPLE_DATA", true);
const startMonth = readInteger(env, "FINANCIAL_YEAR_START_MONTH", 4, 1, 12);
const level = readText(env, "LOG_LEVEL", "info");

const database = openDatabase(databasePath);
applyMigrations(database);
const clock = new SystemClock();
const calendar = new FinancialYearCalendar(startMonth);
const { server, services } = buildApp({ database, clock, calendar, logger: { level } });

if (seed) {
  const seeded = await seedSampleData(services, clock, calendar);
  server.log.info(seeded ? "Sample data added." : "Sample data already present.");
}

for (const signal of ["SIGINT", "SIGTERM"] as const) {
  process.once(signal, () => {
    void server.close().then(() => process.exit(0));
  });
}

await server.listen({ port, host });
