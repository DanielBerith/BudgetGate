import { describe, expect, it } from "vitest";
import { FinancialYearCalendar } from "../../../src/domain/budgets/financial-year-calendar.js";

describe("financial year calendar", () => {
  const april = new FinancialYearCalendar(4);

  it.each([
    ["2026-04-01", 2026],
    ["2026-06-15", 2026],
    ["2027-03-31", 2026],
    ["2026-03-31", 2025],
    ["2027-01-01", 2026],
  ])("puts %s in financial year %d", (date, year) => {
    expect(april.yearOf(date)).toBe(year);
  });

  it("numbers a year by the year it starts in", () => {
    expect(april.period(2026)).toEqual({ year: 2026, label: "2026/27", start: "2026-04-01", end: "2027-03-31" });
    expect(april.label(2099)).toBe("2099/00");
    expect(april.endOf(2027)).toBe("2028-03-31");
  });

  it("follows the calendar year with a January start", () => {
    const calendar = new FinancialYearCalendar(1);
    expect(calendar.yearOf("2026-12-31")).toBe(2026);
    expect(calendar.period(2026)).toEqual({ year: 2026, label: "2026", start: "2026-01-01", end: "2026-12-31" });
  });

  it("handles a start in any month", () => {
    const october = new FinancialYearCalendar(10);
    expect(october.yearOf("2026-09-30")).toBe(2025);
    expect(october.yearOf("2026-10-01")).toBe(2026);
    expect(october.period(2026)).toMatchObject({ start: "2026-10-01", end: "2027-09-30" });
    const march = new FinancialYearCalendar(3);
    expect(march.endOf(2027)).toBe("2028-02-29");
  });

  it("says how much of the year has passed by the end of a day", () => {
    expect(april.elapsedPercent(2026, "2026-03-31")).toBe(0);
    expect(april.elapsedPercent(2026, "2026-04-01")).toBe(0.3);
    expect(april.elapsedPercent(2026, "2026-06-15")).toBe(20.8);
    expect(april.elapsedPercent(2026, "2026-09-30")).toBe(50.1);
    expect(april.elapsedPercent(2026, "2027-03-31")).toBe(100);
    expect(april.elapsedPercent(2026, "2028-01-01")).toBe(100);
  });

  it.each([0, 13, 4.5])("refuses a start month of %d", (month) => {
    expect(() => new FinancialYearCalendar(month)).toThrow(RangeError);
  });
});
