import { BusinessRuleError } from "./errors.js";
import { Money } from "./money.js";

const codePattern = /^[A-Z0-9-]+$/;

export const Guard = {
  text(value: string | null | undefined, field: string, maxLength: number): string {
    const trimmed = value?.trim() ?? "";
    if (trimmed.length === 0) {
      throw new BusinessRuleError("required", `${field} is required.`);
    }
    if (trimmed.length > maxLength) {
      throw new BusinessRuleError("too_long", `${field} must be at most ${maxLength} characters.`);
    }
    return trimmed;
  },

  optionalText(value: string | null | undefined, field: string, maxLength: number): string | null {
    return value === null || value === undefined || value.trim().length === 0 ? null : Guard.text(value, field, maxLength);
  },

  /** Trims and upper-cases a code made of letters, digits and dashes. */
  code(value: string | null | undefined, field: string, maxLength: number): string {
    const code = Guard.text(value, field, maxLength).toUpperCase();
    if (!codePattern.test(code)) {
      throw new BusinessRuleError("invalid_code", `${field} can only contain letters, digits and dashes.`);
    }
    return code;
  },

  positiveAmount(value: number, field: string): number {
    if (!(value > 0)) {
      throw new BusinessRuleError("invalid_amount", `${field} must be greater than zero.`);
    }
    if (!Money.hasValidScale(value)) {
      throw new BusinessRuleError("invalid_amount", `${field} can have at most ${Money.decimals} decimals.`);
    }
    return value;
  },

  nonNegativeAmount(value: number, field: string): number {
    return value === 0 ? 0 : Guard.positiveAmount(value, field);
  },

  percentage(value: number, field: string): number {
    if (!Number.isInteger(value) || value < 1 || value > 100) {
      throw new BusinessRuleError("invalid_percentage", `${field} must be between 1 and 100.`);
    }
    return value;
  },
};
