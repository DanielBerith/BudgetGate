import { z } from "zod";
import { BudgetCategory, Department, ReferenceItem } from "../../domain/reference/reference-item.js";
import { ConflictError } from "../common/errors.js";
import { mapPage, type Paged } from "../common/paging.js";
import type { Transaction } from "../common/ports.js";
import { code, object, pagingShape, parse, query, text } from "../common/validation.js";
import { found, type AppUnitOfWork, type ReferenceItemRepository, type Repositories } from "../repositories.js";

export const DepartmentEntity = "Department";
export const CategoryEntity = "Category";

export interface ReferenceItemDto {
  id: number;
  code: string;
  name: string;
  isActive: boolean;
  createdAt: Date;
}

export function toReferenceItemDto(item: ReferenceItem): ReferenceItemDto {
  return { id: item.id, code: item.code, name: item.name, isActive: item.isActive, createdAt: item.createdAt };
}

export const createReferenceItemRequest = object({ code: code(ReferenceItem.CodeMaxLength), name: text(ReferenceItem.NameMaxLength) });

export const renameReferenceItemRequest = object({ name: text(ReferenceItem.NameMaxLength) });

export const referenceItemQuery = z.object({ search: query.text(100), isActive: query.boolean(), ...pagingShape });

/** Loads an item that a new budget or requisition is about to use, and checks that it is active. */
export function requireActive<T extends ReferenceItem>(items: ReferenceItemRepository<T>, entityName: string, id: number): T {
  const item = found(items.get(id), entityName, id);
  item.ensureActive();
  return item;
}

abstract class ReferenceItemService<T extends ReferenceItem> {
  readonly #uow: AppUnitOfWork;
  abstract readonly entityName: string;

  constructor(uow: AppUnitOfWork) {
    this.#uow = uow;
  }

  protected abstract items(tx: Repositories): ReferenceItemRepository<T>;
  protected abstract newItem(code: string, name: string, now: Date): T;
  protected abstract switchOff(tx: Transaction<Repositories>, item: T): void;

  list(input: unknown): Paged<ReferenceItemDto> {
    const filter = parse(referenceItemQuery, input);
    return this.#uow.read((tx) => mapPage(this.items(tx).list(filter), toReferenceItemDto));
  }

  get(id: number): ReferenceItemDto {
    return this.#uow.read((tx) => toReferenceItemDto(this.#load(tx, id)));
  }

  create(actor: string, input: unknown): Promise<ReferenceItemDto> {
    const request = parse(createReferenceItemRequest, input);
    return this.#uow.write(actor, (tx) => {
      const item = this.newItem(request.code, request.name, tx.now);
      if (this.items(tx).codeTaken(item.code)) {
        throw new ConflictError(`${this.entityName} code ${item.code} is already in use.`);
      }
      this.items(tx).add(item);
      tx.save();
      return toReferenceItemDto(item);
    });
  }

  rename(actor: string, id: number, input: unknown): Promise<ReferenceItemDto> {
    const request = parse(renameReferenceItemRequest, input);
    return this.#change(actor, id, (_, item) => item.rename(request.name));
  }

  activate(actor: string, id: number): Promise<ReferenceItemDto> {
    return this.#change(actor, id, (_, item) => item.activate());
  }

  deactivate(actor: string, id: number): Promise<ReferenceItemDto> {
    return this.#change(actor, id, (tx, item) => this.switchOff(tx, item));
  }

  #load(tx: Repositories, id: number): T {
    return found(this.items(tx).get(id), this.entityName, id);
  }

  #change(actor: string, id: number, change: (tx: Transaction<Repositories>, item: T) => void): Promise<ReferenceItemDto> {
    return this.#uow.write(actor, (tx) => {
      const item = this.#load(tx, id);
      change(tx, item);
      tx.save();
      return toReferenceItemDto(item);
    });
  }
}

export class DepartmentService extends ReferenceItemService<Department> {
  readonly entityName = DepartmentEntity;

  protected items(tx: Repositories) {
    return tx.departments;
  }

  protected newItem(code: string, name: string, now: Date): Department {
    return Department.create(code, name, now);
  }

  protected switchOff(tx: Transaction<Repositories>, item: Department): void {
    item.deactivate(tx.requisitions.holdingBudgetCount(item.id));
  }
}

export class CategoryService extends ReferenceItemService<BudgetCategory> {
  readonly entityName = CategoryEntity;

  protected items(tx: Repositories) {
    return tx.categories;
  }

  protected newItem(code: string, name: string, now: Date): BudgetCategory {
    return BudgetCategory.create(code, name, now);
  }

  protected switchOff(_tx: Transaction<Repositories>, item: BudgetCategory): void {
    item.deactivate();
  }
}
