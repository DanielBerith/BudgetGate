import Fastify, { type FastifyInstance, type FastifyServerOptions } from "fastify";
import type { Clock } from "../application/common/ports.js";
import type { Repositories } from "../application/repositories.js";
import { createServices, type Services } from "../application/services.js";
import type { FinancialYearCalendar } from "../domain/budgets/financial-year-calendar.js";
import { EventDispatcher } from "../infrastructure/events/event-dispatcher.js";
import type { AppDatabase } from "../infrastructure/persistence/database.js";
import { createRepositories } from "../infrastructure/persistence/repositories.js";
import { SqliteUnitOfWork } from "../infrastructure/persistence/unit-of-work.js";
import { registerJsonBodies } from "./http.js";
import { registerProblemHandling } from "./problems.js";
import { auditRoutes } from "./routes/audit-routes.js";
import { budgetRoutes, referenceRoutes, requisitionRoutes } from "./routes/budget-routes.js";

export interface AppOptions {
  database: AppDatabase;
  clock: Clock;
  calendar: FinancialYearCalendar;
  logger?: FastifyServerOptions["logger"];
}

export interface App {
  server: FastifyInstance;
  services: Services;
  events: EventDispatcher;
}

export function buildApp(options: AppOptions): App {
  const server = Fastify({ logger: options.logger ?? false });
  const events = new EventDispatcher((message, error) => server.log.error({ err: error }, message));
  const uow = new SqliteUnitOfWork<Repositories>(options.database, options.clock, events, createRepositories);
  const services = createServices(uow, options.clock, options.calendar);

  registerJsonBodies(server);
  registerProblemHandling(server);
  referenceRoutes(server, services);
  budgetRoutes(server, services);
  requisitionRoutes(server, services);
  auditRoutes(server, services.audit);
  server.addHook("onClose", async () => options.database.close());
  return { server, services, events };
}
