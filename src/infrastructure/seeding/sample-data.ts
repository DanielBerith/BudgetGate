import { SystemActor, type Clock } from "../../application/common/ports.js";
import type { Services } from "../../application/services.js";
import type { FinancialYearCalendar } from "../../domain/budgets/financial-year-calendar.js";
import { dateOf } from "../../domain/common/dates.js";

type Line = [category: string, description: string, quantity: number, unitPrice: number];

/** Adds one example of every case through the services, for the current financial year. Returns false if data exists. */
export async function seedSampleData(services: Services, clock: Clock, calendar: FinancialYearCalendar): Promise<boolean> {
  if (services.departments.list({}).totalCount > 0) {
    return false;
  }
  const departments = new Map<string, number>();
  const categories = new Map<string, number>();
  const idOf = (ids: Map<string, number>, code: string) => ids.get(code) ?? 0;

  for (const [code, name] of [
    ["OPS", "Operations"],
    ["IT", "Information Technology"],
    ["MKT", "Marketing"],
    ["FAC", "Facilities"],
    ["ARC", "Archive Unit"],
  ] as const) {
    departments.set(code, (await services.departments.create(SystemActor, { code, name })).id);
  }
  for (const [code, name] of [
    ["EQUIP", "Equipment"],
    ["SUPPLIES", "Office Supplies"],
    ["TRAVEL", "Travel"],
    ["TRAINING", "Training"],
    ["FURN", "Furniture"],
  ] as const) {
    categories.set(code, (await services.categories.create(SystemActor, { code, name })).id);
  }

  const year = calendar.yearOf(dateOf(clock.now()));
  const budget = (department: string, category: string, financialYear: number, amount: number, warningThresholdPercent?: number) =>
    services.budgets.create(SystemActor, {
      departmentId: idOf(departments, department),
      categoryId: idOf(categories, category),
      financialYear,
      amount,
      warningThresholdPercent,
    });
  await budget("OPS", "EQUIP", year, 50_000);
  await budget("OPS", "SUPPLIES", year, 5_000);
  await budget("OPS", "TRAVEL", year, 12_000);
  await budget("OPS", "FURN", year, 4_000);
  await budget("IT", "EQUIP", year, 80_000);
  await budget("IT", "TRAINING", year, 10_000, 90);
  await budget("MKT", "TRAVEL", year, 8_000);
  await budget("FAC", "SUPPLIES", year, 3_000);
  await budget("OPS", "EQUIP", year + 1, 55_000);

  const requisitions = services.requisitions;
  const draft = async (requester: string, department: string, title: string, financialYear: number, ...lines: Line[]) => {
    const requisition = await requisitions.create(requester, {
      departmentId: idOf(departments, department),
      financialYear,
      title,
      lines: lines.map(([category, description, quantity, unitPrice]) => ({
        categoryId: idOf(categories, category),
        description,
        quantity,
        unitPrice,
      })),
    });
    return requisition.id;
  };

  const laptops = await draft("requester1", "OPS", "Laptops for new starters", year, ["EQUIP", "Laptop", 3, 1_450]);
  await requisitions.submit("requester1", laptops);
  await requisitions.approve("approver1", laptops, { comment: "Within budget" });
  await requisitions.convertToOrder("buyer1", laptops);

  const paper = await draft("requester1", "OPS", "Printer paper and toner", year, ["SUPPLIES", "Paper box", 20, 45.5], ["SUPPLIES", "Toner cartridge", 4, 120]);
  await requisitions.submit("requester1", paper);
  await requisitions.approve("approver1", paper, {});

  const servers = await draft("requester2", "IT", "Server replacement", year, ["EQUIP", "Server", 1, 62_000], ["EQUIP", "Rack accessories", 2, 1_000]);
  await requisitions.submit("requester2", servers);

  const tradeFair = await draft("requester3", "MKT", "Trade fair travel", year, ["TRAVEL", "Return flight", 2, 3_400]);
  await requisitions.submit("requester3", tradeFair);
  await requisitions.approve("approver1", tradeFair, { comment: "Agreed at planning" });
  await requisitions.convertToOrder("buyer1", tradeFair);

  await draft("requester3", "MKT", "Client visit travel", year, ["TRAVEL", "Return flight", 1, 2_000]);

  const conference = await draft("requester1", "OPS", "Conference trip", year, ["TRAVEL", "Conference package", 1, 1_500]);
  await requisitions.submit("requester1", conference);
  await requisitions.reject("approver1", conference, { reason: "Not a priority this year" });

  const course = await draft("requester2", "IT", "Certification course", year, ["TRAINING", "Course seat", 3, 800]);
  await requisitions.submit("requester2", course);
  await requisitions.approve("approver1", course, {});
  await requisitions.cancel("requester2", course, { reason: "Course postponed by the provider" });

  await draft("requester4", "FAC", "Cleaning supplies", year, ["SUPPLIES", "Cleaning kit", 30, 15]);
  await draft("requester4", "FAC", "Site visit travel", year, ["TRAVEL", "Train tickets", 2, 150]);
  await draft("requester1", "OPS", "Workshop chairs", year, ["FURN", "Chair", 6, 250]);
  await services.categories.deactivate(SystemActor, idOf(categories, "FURN"));

  const nextYear = await draft("requester1", "OPS", "Replacement laptops", year + 1, ["EQUIP", "Laptop", 10, 1_400]);
  await requisitions.submit("requester1", nextYear);

  await services.departments.deactivate(SystemActor, idOf(departments, "ARC"));
  return true;
}
