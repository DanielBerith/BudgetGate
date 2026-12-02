import { describe, expect, it } from "vitest";
import { BudgetCategory, Department } from "../../../src/domain/reference/reference-item.js";
import { Now, ruleError } from "../support/test-data.js";

describe("departments", () => {
  it("are created active with an upper-case code", () => {
    const department = Department.create(" ops-2 ", "  Operations  ", Now);
    expect(department).toMatchObject({ code: "OPS-2", name: "Operations", isActive: true, createdAt: Now, kind: "Department" });
  });

  it.each([
    ["", "Name", "required", "Code is required."],
    ["OPS 2", "Name", "invalid_code", "Code can only contain letters, digits and dashes."],
    ["X".repeat(21), "Name", "too_long", "Code must be at most 20 characters."],
    ["OPS", " ", "required", "Name is required."],
    ["OPS", "x".repeat(101), "too_long", "Name must be at most 100 characters."],
  ])("refuse code %j and name %j", (code, name, errorCode, message) => {
    const error = ruleError(() => Department.create(code, name, Now));
    expect([error.code, error.message]).toEqual([errorCode, message]);
  });

  it("can be renamed", () => {
    const department = Department.create("OPS", "Operations", Now);
    department.rename(" Operations and Logistics ");
    expect(department.name).toBe("Operations and Logistics");
    expect(ruleError(() => department.rename("")).code).toBe("required");
  });

  it("are deactivated only when no requisition holds their budget", () => {
    const department = Department.create("OPS", "Operations", Now);
    const one = ruleError(() => department.deactivate(1));
    expect([one.code, one.message]).toEqual(["department_has_open_requisitions", "Department OPS has 1 requisition holding budget and cannot be deactivated."]);
    expect(ruleError(() => department.deactivate(3)).message).toBe("Department OPS has 3 requisitions holding budget and cannot be deactivated.");
    department.deactivate(0);
    expect(department.isActive).toBe(false);
  });

  it("say so when switched off or on twice", () => {
    const department = Department.create("OPS", "Operations", Now);
    expect(ruleError(() => department.activate()).code).toBe("department_already_active");
    department.deactivate(0);
    const again = ruleError(() => department.deactivate(2));
    expect([again.code, again.message]).toEqual(["department_already_inactive", "Department OPS is already inactive."]);
    department.activate();
    expect(department.isActive).toBe(true);
  });

  it("refuse to be used while inactive", () => {
    const department = Department.create("OPS", "Operations", Now);
    department.ensureActive();
    department.deactivate(0);
    const error = ruleError(() => department.ensureActive());
    expect([error.code, error.message]).toEqual(["department_inactive", "Department OPS is inactive."]);
  });
});

describe("categories", () => {
  it("are switched off and on with their own codes", () => {
    const category = BudgetCategory.create("travel", "Travel", Now);
    expect(category.code).toBe("TRAVEL");
    category.deactivate();
    expect(ruleError(() => category.ensureActive()).code).toBe("category_inactive");
    expect(ruleError(() => category.deactivate()).message).toBe("Category TRAVEL is already inactive.");
    category.activate();
    expect(ruleError(() => category.activate()).code).toBe("category_already_active");
  });

  it("are restored as stored", () => {
    const category = BudgetCategory.restore({ id: 4, version: 2, code: "FURN", name: "Furniture", isActive: false, createdAt: Now });
    expect([category.id, category.version, category.isActive]).toEqual([4, 2, false]);
  });
});
