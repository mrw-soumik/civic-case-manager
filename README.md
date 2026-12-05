# Civic Case Manager

A service request and case management system for a municipality: residents submit requests, the system routes them to the right department with a service target, supervisors assign them, agents work them, and every step is kept in an audit history that feeds a supervisor report.

[![CI](https://github.com/mrw-soumik/civic-case-manager/actions/workflows/ci.yml/badge.svg)](https://github.com/mrw-soumik/civic-case-manager/actions/workflows/ci.yml)

![Supervisor's case list with status, department, priority and overdue flags](docs/screenshots/cases.png)

> Independent portfolio project with synthetic data. Not affiliated with any municipality.

**Built with:** C# and ASP.NET Core 10 (minimal APIs), Entity Framework Core 10 with SQL Server migrations (SQLite for local runs and tests), JWT authentication with role-based access, React 19 with TypeScript and Vite, xUnit integration tests, a browser end-to-end test with axe-core accessibility checks, Docker Compose (SQL Server, API, nginx) and GitHub Actions.

## What it does

| Role | Can |
|---|---|
| Resident | Submit requests, see and comment on their own requests |
| Agent | See their department's cases, start and resolve the cases assigned to them, comment |
| Supervisor | See every case, assign agents, reject, close or reopen cases, view the report |

- **Routing and service targets.** Each category goes to a department (potholes to Public Works, missed collections to Waste Management, and so on), with a target of 24 hours to 10 days by priority. Residents can't set priority; staff can at intake.
- **Workflow rules.** Every status change is checked against the role, the case's current status and its assignment. Resolving, rejecting and reopening need a note.
- **Audit history.** Every action is recorded with who, when, the status change and the note. There is no endpoint to edit or delete history, and the database refuses deletes that would orphan it.
- **No lost updates.** Each change must carry the case version the user saw; if someone else changed the case first, the API returns 409 and the user reloads.
- **Privacy by scope.** Cases outside a user's scope return 404, so their existence isn't revealed.
- **Reporting.** Case counts by status, open cases by department, overdue cases and average time to resolve.

### Workflow

```mermaid
stateDiagram-v2
    [*] --> New: resident or staff submits
    New --> Triaged: supervisor assigns an agent
    New --> Rejected: supervisor, with a note
    Triaged --> InProgress: assigned agent or supervisor
    Triaged --> Rejected: supervisor, with a note
    InProgress --> Resolved: assigned agent or supervisor, with a note
    Resolved --> Closed: supervisor
    Resolved --> InProgress: supervisor reopens, with a note
```

| A supervisor's view of a case | The completed history |
|---|---|
| ![Case with assignment, note and the actions allowed for this user](docs/screenshots/case-actions.png) | ![History from submission to closure, with the resolution note](docs/screenshots/case-history.png) |

## Requirements and where they are tested

| ID | Requirement | Acceptance check |
|---|---|---|
| US-01 | A resident's request is routed to the right department, gets a service target and is logged | `A_resident_request_is_routed_given_a_target_and_logged` |
| US-02 | Residents see only their requests, agents only their department's; other cases return 404 | `Each_role_sees_only_its_own_scope`, `Visibility_is_scoped_by_role` |
| US-03 | Only supervisors assign, and only to an agent in the case's department; assignment triages a new case | `Assignment_is_for_supervisors_and_agents_of_the_right_department` |
| US-04 | Status changes follow the workflow by role, state and assignment; notes where required | `Roles_and_states_limit_what_can_happen`, `Allowed_transitions_depend_on_role_and_assignment`, `Checks_explain_why_a_transition_is_refused` |
| US-05 | Every action is in the case history, in order, with actor, time and note | `A_case_moves_through_its_lifecycle_with_a_complete_audit_history` |
| US-06 | A change based on a stale version is refused | `A_stale_version_cannot_overwrite_someone_elses_change` |
| US-07 | Overdue cases are flagged, filterable and reported | `Overdue_cases_are_flagged_filtered_and_reported`, `Overdue_means_open_and_past_the_target` |
| US-08 | Invalid input returns field-level validation messages | `Invalid_input_comes_back_as_validation_problems` |
| US-09 | Sign-in tokens expire, wrong passwords are refused and sign-in attempts are rate-limited | `Tokens_expire_after_their_lifetime`, `Sign_in_issues_a_working_token_and_rejects_wrong_passwords`, `Sign_in_attempts_are_rate_limited` |
| US-10 | The web app works end to end for each role and passes automated axe-core checks for WCAG 2.1 A and AA in light and dark mode, on desktop and phone | `web/e2e/smoke.mjs` |

The 26 tests (rules and API) run in CI twice: once on SQLite, and once on SQL Server with the real migrations applied. The end-to-end test signs in as a resident, a supervisor and an agent, takes one request from submission to closure through the UI, and runs axe-core on all 10 screens (0 automated violations). Automated checks catch many issues but don't establish full WCAG conformance; a manual review with assistive technology is listed under next steps.

## Architecture

```mermaid
flowchart LR
    B[Browser: React app] -->|/api, JWT| N[nginx]
    N --> A[ASP.NET Core API]
    A -->|EF Core| D[(SQL Server)]
```

```
src/CaseManager.Api/
  Domain/      routing, service targets, access and workflow rules (plain C#, unit-tested)
  Data/        EF Core context, SQL Server migrations, synthetic sample data
  Auth/        token service and the demo user directory
  Endpoints/   minimal API endpoints, request and response contracts
tests/CaseManager.Tests/   rule tests and API integration tests (WebApplicationFactory)
web/                       React app, nginx config, end-to-end test
```

| Endpoint | Who | Purpose |
|---|---|---|
| `POST /api/auth/token` | anyone (demo only) | Sign in as a demo user, rate-limited |
| `GET /api/cases` | signed in | List cases in your scope; filter by status, department, overdue or title; paged |
| `POST /api/cases` | signed in | Submit a request |
| `GET /api/cases/{id}` | in scope | Case details, history and the actions you're allowed to take |
| `POST /api/cases/{id}/assignment` | supervisor | Assign an agent (needs the case version) |
| `POST /api/cases/{id}/transitions` | by workflow | Change status (needs the case version) |
| `POST /api/cases/{id}/comments` | in scope | Add a comment |
| `GET /api/reports/summary` | supervisor | Counts, overdue cases and average time to resolve |
| `GET /openapi/v1.json`, `GET /health` | anyone | OpenAPI description and health check |

## Run it

**Locally** (needs the .NET 10 SDK and Node 22): the Development settings use SQLite, load the sample data and turn on demo sign-in.

```bash
dotnet run --project src/CaseManager.Api        # API on http://localhost:5029 (or set ASPNETCORE_URLS)
cd web && npm ci && npm run dev                 # web app on http://localhost:5173, password "demo"
```

**With Docker** (SQL Server, the API and nginx): open http://localhost:8080 and use the password "demo". SQL Server's image is x86-64 only, so on Apple silicon turn on Rosetta emulation in Docker Desktop or Colima.

```bash
docker compose up --build
```

**Tests:**

```bash
dotnet test                                                      # rules and API tests on SQLite
TEST_SQLSERVER="Server=localhost,1433;User Id=sa;Password=...;TrustServerCertificate=true" dotnet test
cd web && npm run e2e                                            # with the API and web app running
```

## Security notes

- **Identity.** Demo sign-in exists only when `DemoLogin:Enabled` is set. In production the API expects tokens from an identity provider such as Microsoft Entra ID carrying the same claims (`sub`, `role`, `department`); it only validates them.
- **No committed secrets.** In development and demo mode a fresh signing key is generated at each start. Otherwise `Jwt:SigningKey` must be set, and the API refuses to start without it.
- **Defensive defaults.** Sign-in is rate-limited per client, cases outside your scope return 404, queries are parameterised by EF Core, search wildcards are escaped, and the API container runs as a non-root user.

## Design decisions

- **SQLite locally, SQL Server in CI.** SQL Server doesn't run natively on Apple silicon, so local runs and tests use SQLite, and CI runs the same tests against SQL Server with the migrations applied. Timestamps are stored as UTC `DateTime`, which both providers compare and order correctly.
- **The rules live in one place.** Routing, access and workflow are plain C# in `Domain/`, used by both the endpoints and the UI (each case lists the transitions the caller may make), so the UI never offers an action the API would refuse.
- **An injectable clock.** Service targets, overdue flags and token expiry use `TimeProvider`, so tests control time instead of waiting for it.

## Limitations and next steps

- Connect Microsoft Entra ID instead of the demo user directory.
- A manual accessibility review with a screen reader and keyboard-only use, beyond the automated checks.
- Email or Teams notifications on assignment and resolution, and file attachments.
- Average resolution time is calculated in memory (fine for thousands of cases); move it to SQL as volumes grow.
- Publish a hosted demo (for example Azure App Service with Azure SQL).

## Licence

MIT. See [LICENSE](LICENSE).
