import type { FastifyInstance } from "fastify";
import type { Services } from "../../application/services.js";
import { actorOf, created, idParam } from "../http.js";

export function referenceRoutes(app: FastifyInstance, services: Services): void {
  for (const [path, items] of [
    ["/api/departments", services.departments],
    ["/api/categories", services.categories],
  ] as const) {
    app.get(path, async (request) => items.list(request.query));
    app.get(`${path}/:id`, async (request) => items.get(idParam(request)));
    app.post(path, async (request, reply) => created(reply, path, await items.create(actorOf(request), request.body)));
    app.put(`${path}/:id`, async (request) => items.rename(actorOf(request), idParam(request), request.body));
    app.post(`${path}/:id/deactivate`, async (request) => items.deactivate(actorOf(request), idParam(request)));
    app.post(`${path}/:id/activate`, async (request) => items.activate(actorOf(request), idParam(request)));
  }
}

export function budgetRoutes(app: FastifyInstance, { budgets }: Services): void {
  app.get("/api/budgets", async (request) => budgets.list(request.query));
  app.get("/api/budgets/status", async (request) => budgets.status(request.query));
  app.get("/api/budgets/:id", async (request) => budgets.get(idParam(request)));
  app.post("/api/budgets", async (request, reply) => created(reply, "/api/budgets", await budgets.create(actorOf(request), request.body)));
  app.put("/api/budgets/:id", async (request) => budgets.revise(actorOf(request), idParam(request), request.body));
  app.get("/api/budgets/:id/movements", async (request) => budgets.movements(idParam(request), request.query));
}

export function requisitionRoutes(app: FastifyInstance, { requisitions }: Services): void {
  const base = "/api/requisitions";
  app.get(base, async (request) => requisitions.list(request.query));
  app.get(`${base}/:id`, async (request) => requisitions.get(idParam(request)));
  app.post(base, async (request, reply) => created(reply, base, await requisitions.create(actorOf(request), request.body)));
  app.put(`${base}/:id`, async (request) => requisitions.update(actorOf(request), idParam(request), request.body));
  app.post(`${base}/:id/lines`, async (request, reply) =>
    reply.code(201).send(await requisitions.addLine(actorOf(request), idParam(request), request.body)),
  );
  app.put(`${base}/:id/lines/:lineNumber`, async (request) =>
    requisitions.updateLine(actorOf(request), idParam(request), idParam(request, "lineNumber"), request.body),
  );
  app.delete(`${base}/:id/lines/:lineNumber`, async (request) =>
    requisitions.removeLine(actorOf(request), idParam(request), idParam(request, "lineNumber")),
  );
  app.get(`${base}/:id/budget-check`, async (request) => requisitions.checkBudget(idParam(request)));
  app.post(`${base}/:id/submit`, async (request) => requisitions.submit(actorOf(request), idParam(request)));
  app.post(`${base}/:id/approve`, async (request) => requisitions.approve(actorOf(request), idParam(request), request.body));
  app.post(`${base}/:id/reject`, async (request) => requisitions.reject(actorOf(request), idParam(request), request.body));
  app.post(`${base}/:id/cancel`, async (request) => requisitions.cancel(actorOf(request), idParam(request), request.body));
  app.post(`${base}/:id/order`, async (request) => requisitions.convertToOrder(actorOf(request), idParam(request)));
}
