# BudgetGate

Purchase requisitions with budget control. Each department gets a budget per spending category and
financial year. Submitting a requisition reserves the money and is refused if it exceeds what is
available. Approval, cancellation and ordering then move that money: cancelling releases the
reservation, and converting to an order turns it into actual spend. A status report shows budget,
reserved, spent and available money. Two requests can never reserve the same money.

Backend only: a TypeScript HTTP API on Node.js with Fastify, Drizzle ORM and SQLite
(better-sqlite3), split into domain, application, infrastructure and api layers, with Vitest
unit and integration tests.

## What is built

- **Departments and categories**: create, rename, deactivate and activate.
  - Each has a unique code (letters, digits and dashes, stored in upper case) and a name.
  - A department with requisitions holding budget (submitted or approved) cannot be deactivated.
  - Its drafts stay, but cannot be submitted while it is inactive.
  - An inactive category cannot be used for new budgets or requisition lines, and drafts that use
    it cannot be submitted.
- **Financial years**: a financial year starts on the first day of a configured month (April by
  default) and is numbered by the year it starts in. With an April start, financial year 2026 runs
  from 1 April 2026 to 31 March 2027 and is labelled `2026/27`.
- **Budgets per department, category and financial year**:
  - One budget per combination, set for the current or the next financial year.
  - Amounts are in cents, from 0 up to 1,000,000,000.
  - Each budget has a warning threshold (80% by default).
  - A budget can be revised while its year is open, but never below the money already committed.
  - Every change is written to the budget's movements ledger (allocated, revised, reserved,
    released, spent), with the figures it left behind.
- **Requisitions with lines**: a requisition belongs to one department and one financial year (the
  current one by default, or the next).
  - It holds up to 100 lines. Each line has a category, a description, a quantity and a unit
    price; the amount is quantity × unit price, rounded to cents.
  - Lines and details can be changed while the requisition is a draft.
- **Submitting reserves budget**:
  - The lines are added up per category and compared with the department's budgets for the year.
  - If every category is covered, the money is reserved in each budget. Otherwise nothing is
    reserved, and the answer is `422` with the full budget check: per category the amount
    requested, the money available and the shortfall, or that there is no budget.
  - The same check is available without side effects at `GET /api/requisitions/{id}/budget-check`.
  - Requisitions for a financial year that has ended cannot be submitted.
- **Statuses**: `Draft → Submitted → Approved → Ordered`, `Submitted → Rejected`, and `Draft`,
  `Submitted` or `Approved → Cancelled`. Any other change is refused with `409 Conflict`.
  - **Approve**: the person who submitted cannot approve; the comment is optional.
  - **Reject**: needs a reason, and releases the reservation.
  - **Cancel**: needs a reason, and releases any reservation.
  - **Convert to an order**: turns the reservation into spend and gives the order a number such
    as `PO-2026-00012`.
- **Budget status**: `GET /api/budgets/status` gives, for a financial year:
  - per department and category: budget, reserved, spent, available and percentage used, plus
    whether the warning threshold was reached;
  - totals per department and for the year;
  - how much of the year has passed.
- **Safe against two requests reserving the same money**:
  - Every write runs in one SQLite transaction that takes the write lock before it reads, so
    submissions, revisions, rejections, cancellations and orders on the same budget are handled
    one after the other, and each sees what the one before it reserved.
  - Every budget and requisition also carries a version number, and saving a stale copy fails.
  - The integration tests fire concurrent submissions at one budget and check that exactly the
    affordable ones succeed.
- **Audit trail**: every insert, update and delete of every record is written to an audit table
  in the same transaction. Each entry records the changed values, the actor (from the `X-Actor`
  header) and the time. Status changes are summarised as "Status changed from X to Y".
- **Domain events**: `BudgetThresholdReached` is raised when a budget's committed money reaches
  its warning threshold. It is raised once, and again only after use falls back below the
  threshold. `RequisitionApproved` is raised on approval. Both are published after the
  transaction commits to any handler registered on the event dispatcher. No handlers are
  registered yet; they are the hook for the features below.
- **Lists**: every list endpoint supports filters plus `page` and `pageSize` (max 100). Each
  returns `items`, `page`, `pageSize`, `totalCount`, `totalPages`, `hasPreviousPage` and
  `hasNextPage`.
- **Seed data** covering each case above, for the current financial year:
  - departments `OPS` (1), `IT` (2), `MKT` (3), `FAC` (4) and `ARC` (5, inactive);
  - categories `EQUIP` (1), `SUPPLIES` (2), `TRAVEL` (3), `TRAINING` (4) and `FURN` (5, inactive);
  - budgets 1 to 8 for this year and budget 9 for next year; budget 5 (IT equipment) and
    budget 7 (marketing travel) are past their warning threshold;
  - requisitions 1 and 4: ordered;
  - requisition 2: approved;
  - requisition 3: submitted;
  - requisition 5: a draft that the budget cannot cover;
  - requisition 6: rejected;
  - requisition 7: cancelled after approval;
  - requisition 8: a draft that passes the check;
  - requisition 9: a draft for a category without a budget;
  - requisition 10: a draft that uses the inactive category;
  - requisition 11: submitted for next year.

## Not built yet

These are deliberately left for later. The domain events above leave room for them, and so does
the design: the approval is a single step on the requisition, and budgets keep a movements ledger.

- Multi-level approval
- Budget transfers
- Supplier catalogue
- Goods receiving
- Multi-currency

Authentication is also outside the current scope: the `X-Actor` header only labels audit
entries and decisions.

## Requirements

- Node.js 22 or later, with npm

## Build, run and test

From the repository root:

```bash
npm install
npm run build
npm test
npm start
```

`npm test` runs the unit and integration tests; `npm run test:unit` and
`npm run test:integration` run one group, and `npm run typecheck` checks the types of the
source and the tests. `npm run dev` starts the API from the TypeScript sources without a build.

The API listens on `http://localhost:5083`. On start-up it applies the migrations in `drizzle/`
to a SQLite file named `budgetgate.db` in the current folder, then loads the seed data if the
database is empty. Delete the file to start over.

Settings are read from environment variables:

| Variable | Default | Meaning |
| --- | --- | --- |
| `PORT` | `5083` | Port to listen on |
| `HOST` | `127.0.0.1` | Address to listen on |
| `DATABASE_PATH` | `budgetgate.db` | SQLite database file |
| `SEED_SAMPLE_DATA` | `true` | Load sample data into an empty database |
| `FINANCIAL_YEAR_START_MONTH` | `4` | Month the financial year starts in (1 to 12) |
| `LOG_LEVEL` | `info` | Log level (`fatal`, `error`, `warn`, `info`, `debug`) |

To add a migration after changing `src/infrastructure/persistence/schema.ts`:

```bash
npm run db:generate
```

## Example requests

The ids below are those of the seed data (see the list above).

```bash
# Budget status for this financial year, and for the IT department only
curl "http://localhost:5083/api/budgets/status"
curl "http://localhost:5083/api/budgets/status?departmentId=2"

# Budgets past their warning threshold, and the ledger of the IT equipment budget
curl "http://localhost:5083/api/budgets?thresholdReached=true"
curl "http://localhost:5083/api/budgets/5/movements"

# The draft the budget cannot cover: the check, then a submission that is refused with it
curl "http://localhost:5083/api/requisitions/5/budget-check"
curl -X POST http://localhost:5083/api/requisitions/5/submit -H "X-Actor: requester3"

# Submit the draft that passes, approve it as someone else, and turn it into an order
curl -X POST http://localhost:5083/api/requisitions/8/submit -H "X-Actor: requester4"
curl -X POST http://localhost:5083/api/requisitions/8/approve -H "X-Actor: approver1" \
     -H "Content-Type: application/json" -d '{"comment":"Fine"}'
curl -X POST http://localhost:5083/api/requisitions/8/order -H "X-Actor: buyer1"

# Reject the submitted server replacement, which releases its reservation
curl -X POST http://localhost:5083/api/requisitions/3/reject -H "X-Actor: approver1" \
     -H "Content-Type: application/json" -d '{"reason":"Wait for the new contract"}'

# A new requisition with a line
curl -X POST http://localhost:5083/api/requisitions -H "X-Actor: requester1" \
     -H "Content-Type: application/json" \
     -d '{"departmentId":1,"title":"Desk lamps","lines":[{"categoryId":2,"description":"Desk lamp","quantity":4,"unitPrice":24.5}]}'

# Ordered requisitions of OPS, and the audit history of requisition 1
curl "http://localhost:5083/api/requisitions?departmentId=1&status=Ordered"
curl "http://localhost:5083/api/audit?entityType=Requisition&entityId=1"
```

## Endpoints

| Method | Path | Purpose |
| --- | --- | --- |
| GET | `/api/departments`, `/api/categories` | List (`search`, `isActive`, paging) |
| GET | `/api/departments/{id}`, `/api/categories/{id}` | Get one |
| POST | `/api/departments`, `/api/categories` | Create (`code`, `name`) |
| PUT | `/api/departments/{id}`, `/api/categories/{id}` | Rename (`name`) |
| POST | `/api/departments/{id}/deactivate`, `/activate` (same for categories) | Change the active flag |
| GET | `/api/budgets` | List (`financialYear`, `departmentId`, `categoryId`, `thresholdReached`, paging) |
| GET | `/api/budgets/{id}` | Budget with its figures |
| POST | `/api/budgets` | Create (`departmentId`, `categoryId`, `financialYear`, `amount`, optional `warningThresholdPercent`) |
| PUT | `/api/budgets/{id}` | Revise (`amount`, optional `warningThresholdPercent`) |
| GET | `/api/budgets/{id}/movements` | Movements ledger (`kind`, `requisitionId`, paging) |
| GET | `/api/budgets/status` | Status report (`financialYear`, default the current one; `departmentId`) |
| GET | `/api/requisitions` | List (`departmentId`, `status`, `financialYear`, `requestedBy`, `search`, `createdFrom`, `createdTo`, `minTotal`, `maxTotal`, paging) |
| GET | `/api/requisitions/{id}` | Requisition with lines, reservations and allowed next statuses |
| POST | `/api/requisitions` | Create a draft (`departmentId`, optional `financialYear`, `title`, `justification`, `neededBy`, `lines`) |
| PUT | `/api/requisitions/{id}` | Change a draft's `title`, `justification` and `neededBy` |
| POST | `/api/requisitions/{id}/lines` | Add a line (`categoryId`, `description`, `quantity`, `unitPrice`) |
| PUT, DELETE | `/api/requisitions/{id}/lines/{lineNumber}` | Change or remove a line |
| GET | `/api/requisitions/{id}/budget-check` | Budget check without side effects |
| POST | `/api/requisitions/{id}/submit` | Submit and reserve the money |
| POST | `/api/requisitions/{id}/approve` | Approve (optional `comment`) |
| POST | `/api/requisitions/{id}/reject` | Reject (`reason` required) |
| POST | `/api/requisitions/{id}/cancel` | Cancel (`reason` required) |
| POST | `/api/requisitions/{id}/order` | Convert to an order |
| GET | `/api/audit` | Audit entries (`entityType`, `entityId`, `action`, `actor`, `from`, `to`, paging) |

Errors use problem details (`application/problem+json`):

- `400` for invalid input, with field errors.
- `404` for unknown records and routes.
- `409` for invalid status changes, duplicates and stale updates.
- `422` for broken business rules, with a `code`, and a `budgetCheck` object when a submission
  does not fit the budgets.

## Project layout

```
src/
  domain/          Departments, categories, budgets, requisitions, budget checker, financial year calendar
  application/     Use cases, request validation, paging, DTOs, repository ports
  infrastructure/  Drizzle schema and repositories, change tracking with audit, events, seed data
  api/             Fastify routes, error mapping, settings, server start-up
drizzle/           Generated SQL migrations
test/
  unit/            Domain and validation rules, no database
  integration/     The HTTP API against an in-memory SQLite database, including concurrent requests
```

The calculation and rule logic lives in plain classes without database access:

- `Budget`
- `BudgetFigures`
- `BudgetChecker`
- `Requisition`
- `FinancialYearCalendar`
- the status transition table

Routes only read the request and call an application service. Times come from a `Clock`, so
tests use a manual clock.

## License

Released under the MIT License. See [LICENSE](LICENSE).
