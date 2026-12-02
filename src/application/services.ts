import { AuditService } from "./audit/audit-service.js";
import { BudgetService } from "./budgets/budget-service.js";
import type { Clock } from "./common/ports.js";
import type { FinancialYearCalendar } from "../domain/budgets/financial-year-calendar.js";
import { CategoryService, DepartmentService } from "./reference/reference-service.js";
import type { AppUnitOfWork, Repositories } from "./repositories.js";
import { RequisitionService } from "./requisitions/requisition-service.js";

export interface Services {
  departments: DepartmentService;
  categories: CategoryService;
  budgets: BudgetService;
  requisitions: RequisitionService;
  audit: AuditService<Repositories>;
}

export function createServices(uow: AppUnitOfWork, clock: Clock, calendar: FinancialYearCalendar): Services {
  return {
    departments: new DepartmentService(uow),
    categories: new CategoryService(uow),
    budgets: new BudgetService(uow, clock, calendar),
    requisitions: new RequisitionService(uow, clock, calendar),
    audit: new AuditService(uow),
  };
}
