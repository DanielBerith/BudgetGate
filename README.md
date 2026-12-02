# BudgetGate

Purchase requisitions with budget control. Each department gets a budget per spending category and
financial year. Submitting a requisition reserves the money and is refused if it exceeds what is
available. Approval, cancellation and ordering then move that money: cancelling releases the
reservation, and converting to an order turns it into actual spend. A status report shows budget,
reserved, spent and available money. Two requests can never reserve the same money.

Backend only: a .NET 10 minimal API with EF Core and SQLite, split into Domain, Application,
Infrastructure and Api projects, with xUnit unit and integration tests.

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
  `Submitted` or `Approved → Cancelled`. Any other change is rejected with `409 Conflict`.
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
  - Every budget carries a version number, and saving a stale copy fails.
  - Submissions, revisions, rejections, cancellations and orders that lose such a race start
    again from the fresh figures. Each retry either reserves the money or answers `422`.
  - The integration tests fire concurrent submissions at one budget and check that exactly the
    affordable ones succeed.
- **Audit trail**: every insert, update and delete of every entity is written to an audit table
  in the same transaction. Each entry records the changed values, the actor (from the `X-Actor`
  header) and the time. Status changes are summarised as "Status changed from X to Y".
- **Domain events**: `BudgetThresholdReached` is raised when a budget's committed money reaches
  its warning threshold. It is raised once, and again only after use falls back below the
  threshold. `RequisitionApproved` is raised on approval. Both are dispatched after the
  transaction commits to any registered `IDomainEventHandler<TEvent>`. No handlers are registered
  yet; they are the hook for the features below.
- **Lists**: every list endpoint supports filters plus `page` and `pageSize` (max 100). Each
  returns `items`, `page`, `pageSize`, `totalCount`, `totalPages`, `hasPreviousPage` and
  `hasNextPage`.
- **Seed data** covering each case above:
  - five departments (one inactive) and five categories (one inactive);
  - budgets for this year and next year, two of them past their warning threshold;
  - requisitions that are ordered, approved, submitted, rejected and cancelled after approval;
  - a draft that the budget cannot cover;
  - a draft for a category without a budget;
  - a draft that passes the check;
  - a draft that uses the inactive category;
  - a submitted requisition for next year.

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

- .NET 10 SDK (10.0.100 or later)

## Build, run and test

From the repository root:

```bash
dotnet build
dotnet test
dotnet run --project src/BudgetGate.Api --launch-profile http
```

The API listens on `http://localhost:5083`. On start-up it:

- applies the EF Core migrations to a SQLite file named `budgetgate.db`, created in
  `src/BudgetGate.Api` when started with `dotnet run`;
- loads the seed data for the current financial year if the database is empty.

Delete the file to start over. The OpenAPI document is at `http://localhost:5083/openapi/v1.json`.

Settings in `src/BudgetGate.Api/appsettings.json`:

| Setting | Default | Meaning |
| --- | --- | --- |
| `ConnectionStrings:BudgetGate` | `Data Source=budgetgate.db` | SQLite database file |
| `Database:ApplyMigrations` | `true` | Apply migrations on start-up |
| `Database:SeedSampleData` | `true` | Load sample data into an empty database |
| `FinancialYear:StartMonth` | `4` | Month in which the financial year starts (1 to 12) |

To add a migration after changing the model:

```bash
dotnet tool restore
dotnet ef migrations add <Name> -p src/BudgetGate.Infrastructure -s src/BudgetGate.Api -o Persistence/Migrations
```

## Example requests

The ids refer to the seed data in a new database.

```bash
# Budget, reserved, spent and available money for the current financial year
curl "http://localhost:5083/api/budgets/status"

# The movements of the IT equipment budget
curl "http://localhost:5083/api/budgets/5/movements"

# Raise a requisition with a line
curl -X POST http://localhost:5083/api/requisitions -H "X-Actor: requester1" \
     -H "Content-Type: application/json" \
     -d '{"departmentId":1,"title":"Desk lamps","lines":[{"categoryId":2,"description":"Desk lamp","quantity":10,"unitPrice":35}]}'

# Check a draft against the budgets without submitting it, then try to submit it (422)
curl "http://localhost:5083/api/requisitions/5/budget-check"
curl -X POST http://localhost:5083/api/requisitions/5/submit -H "X-Actor: requester3"

# Submit, approve as someone else, and turn into an order
curl -X POST http://localhost:5083/api/requisitions/8/submit -H "X-Actor: requester4"
curl -X POST http://localhost:5083/api/requisitions/8/approve -H "X-Actor: approver1" \
     -H "Content-Type: application/json" -d '{"comment":"Within budget"}'
curl -X POST http://localhost:5083/api/requisitions/8/order -H "X-Actor: buyer1"

# Cancel a submitted requisition, which releases its reservation
curl -X POST http://localhost:5083/api/requisitions/3/cancel -H "X-Actor: requester2" \
     -H "Content-Type: application/json" -d '{"reason":"Replaced by a lease"}'

# Audit history of one requisition
curl "http://localhost:5083/api/audit?entityType=Requisition&entityId=1"
```

## Endpoints

| Method | Path | Purpose |
| --- | --- | --- |
| GET | `/api/departments` | List (`search`, `isActive`, paging) |
| GET | `/api/departments/{id}` | Get one |
| POST | `/api/departments` | Create (`code`, `name`) |
| PUT | `/api/departments/{id}` | Rename |
| POST | `/api/departments/{id}/deactivate`, `/activate` | Change the active flag |
| GET, POST, PUT | `/api/categories`, `/api/categories/{id}` | The same for categories |
| POST | `/api/categories/{id}/deactivate`, `/activate` | Change the active flag |
| GET | `/api/budgets` | List (`financialYear`, `departmentId`, `categoryId`, `thresholdReached`, paging) |
| GET | `/api/budgets/{id}` | Get one with its figures |
| POST | `/api/budgets` | Create (`departmentId`, `categoryId`, `financialYear`, `amount`, optional `warningThresholdPercent`) |
| PUT | `/api/budgets/{id}` | Revise the amount or threshold |
| GET | `/api/budgets/{id}/movements` | Movements ledger (`kind`, `requisitionId`, paging) |
| GET | `/api/budgets/status` | Status for a year (`financialYear`, `departmentId`) |
| GET | `/api/requisitions` | List (`departmentId`, `status`, `financialYear`, `requestedBy`, `search`, `createdFrom`, `createdTo`, `minTotal`, `maxTotal`, paging) |
| GET | `/api/requisitions/{id}` | Requisition with lines, reservations and allowed next statuses |
| POST | `/api/requisitions` | Create a draft, optionally with lines |
| PUT | `/api/requisitions/{id}` | Change title, justification and needed-by date of a draft |
| POST | `/api/requisitions/{id}/lines` | Add a line |
| PUT | `/api/requisitions/{id}/lines/{lineNumber}` | Change a line |
| DELETE | `/api/requisitions/{id}/lines/{lineNumber}` | Remove a line |
| GET | `/api/requisitions/{id}/budget-check` | Compare with the budgets without reserving |
| POST | `/api/requisitions/{id}/submit` | Submit and reserve (422 with the budget check if it does not fit) |
| POST | `/api/requisitions/{id}/approve` | Approve (optional `comment`) |
| POST | `/api/requisitions/{id}/reject` | Reject (`reason` required) |
| POST | `/api/requisitions/{id}/cancel` | Cancel (`reason` required) |
| POST | `/api/requisitions/{id}/order` | Convert to an order |
| GET | `/api/audit` | Audit entries (`entityType`, `entityId`, `action`, `actor`, `from`, `to`, paging) |

Errors use problem details:

- `400` for invalid input, with field errors.
- `404` for unknown records.
- `409` for invalid status changes, duplicates and stale updates.
- `422` for broken business rules, with a `code`, and a `budgetCheck` object when a submission
  does not fit the budgets.

## Project layout

```
src/
  BudgetGate.Domain          Budgets, requisitions, budget checker, financial year calendar
  BudgetGate.Application     Use cases, validation, paging, retries, DTOs
  BudgetGate.Infrastructure  EF Core context, audit trail, event dispatch, migrations, seed data
  BudgetGate.Api             Minimal API endpoints and error mapping
tests/
  BudgetGate.UnitTests         Domain and validation rules, no database
  BudgetGate.IntegrationTests  The HTTP API against a real SQLite database, including concurrent requests
```

Calculation and rule logic lives in plain classes without database access: `Budget`,
`BudgetFigures`, `BudgetChecker`, `Requisition`, `FinancialYearCalendar` and the status
transition table. Endpoints only bind the request and call an application service. Times come
from `TimeProvider`, so tests use a fake clock.

## License

Released under the MIT License. See [LICENSE](LICENSE).
