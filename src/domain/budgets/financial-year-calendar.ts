import { addDays, daysBetween, type DateOnly } from "../common/dates.js";
import { round } from "../common/numbers.js";

export interface FinancialYearPeriod {
  year: number;
  label: string;
  start: DateOnly;
  end: DateOnly;
}

/**
 * Financial years start on the first day of a configured month and are numbered by the calendar year in which they
 * start: with an April start, financial year 2026 runs from 1 April 2026 to 31 March 2027 and is labelled "2026/27".
 */
export class FinancialYearCalendar {
  readonly startMonth: number;

  constructor(startMonth: number) {
    if (!Number.isInteger(startMonth) || startMonth < 1 || startMonth > 12) {
      throw new RangeError("The start month must be a whole number from 1 to 12.");
    }
    this.startMonth = startMonth;
  }

  yearOf(date: DateOnly): number {
    const year = Number(date.slice(0, 4));
    return Number(date.slice(5, 7)) >= this.startMonth ? year : year - 1;
  }

  startOf(year: number): DateOnly {
    return `${String(year).padStart(4, "0")}-${String(this.startMonth).padStart(2, "0")}-01`;
  }

  endOf(year: number): DateOnly {
    return addDays(this.startOf(year + 1), -1);
  }

  label(year: number): string {
    return this.startMonth === 1 ? String(year) : `${year}/${String((year + 1) % 100).padStart(2, "0")}`;
  }

  period(year: number): FinancialYearPeriod {
    return { year, label: this.label(year), start: this.startOf(year), end: this.endOf(year) };
  }

  /** The share of the year that has passed by the end of <date>, from 0 to 100, with one decimal. */
  elapsedPercent(year: number, date: DateOnly): number {
    const start = this.startOf(year);
    const end = this.endOf(year);
    if (date < start) {
      return 0;
    }
    if (date >= end) {
      return 100;
    }
    const days = daysBetween(start, end) + 1;
    const elapsed = daysBetween(start, date) + 1;
    return round((elapsed * 100) / days, 1);
  }
}
