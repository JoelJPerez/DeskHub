# DeskHub

[![CI](https://github.com/JoelJPerez/DeskHub/actions/workflows/ci.yml/badge.svg)](https://github.com/JoelJPerez/DeskHub/actions/workflows/ci.yml)

Multi-tenant helpdesk SaaS. Companies (tenants) manage their customers' support tickets with agents, SLAs and real-time updates. Each tenant lives in **its own SQL Server schema**, protected by **its own database user**, so isolation is enforced by the database engine and not only by application code.

> **Status:** Sprints 1 and 2 of 5 are complete. The backend covers tenant provisioning, per-tenant authentication, the full ticket workflow (comments, attachments, assignment, saved views), granular RBAC and isolation tests at the engine and API level. The Angular frontend, the SLA jobs and the full DevOps pipeline come in the next sprints. See the [roadmap](#roadmap).

## Highlights

- **Schema-per-tenant enforced by SQL Server.**
  - Every tenant gets a contained database user (`tenant_acme_user`) whose `DEFAULT_SCHEMA` is its own schema (`tenant_acme`), which it owns.
  - The EF Core model declares **no schema at all**, so SQL Server resolves `[Tickets]` to `[tenant_acme].[Tickets]` for whoever is connected.
  - One model and one set of migrations serve every tenant, with no per-tenant model cache or rewritten migrations.
  - A tenant user that tries to read another schema or the catalog gets error 229 (permission denied).
- **No stored tenant passwords.** Each tenant's database password is derived as `HMAC-SHA256(secret, tenantId)` from a versioned secret. The catalog only stores the secret version, which allows rotation without downtime.
- **Least privilege by identity.**
  - `admin` only bootstraps the database and provisions tenants.
  - `deskhub_app` reads and writes the catalog and Hangfire, and has no access to tenant schemas.
  - Each tenant user only sees its own schema.
  - `dbo` stays empty on purpose, so an unqualified name can never land in a shared place.
- **Asynchronous, idempotent provisioning.**
  - `POST /api/platform/tenants` returns `202 Accepted` and queues a Hangfire job.
  - The job creates the user and schema, runs the migrations with the tenant's own identity, and seeds the default SLA policy, team, settings and owner.
  - Every step is safe to retry. The owner's password is hashed before it reaches the catalog and never travels in job arguments.
- **Tenant resolution.**
  - The tenant comes from the subdomain (`acme.localhost`) or the `X-Tenant` header. If both are present and disagree, the request is rejected.
  - Lookups are cached with `HybridCache` and invalidated by tag.
  - Provisioning, suspended, failed or outdated tenants get a clear 503 or 403.
- **Tokens bound to their tenant.**
  - Access tokens carry a `tid` claim. A `TenantMatch` requirement in the default authorization policy rejects a valid token used against another tenant with 403.
  - Refresh tokens rotate, live in an httpOnly `SameSite=Strict` cookie, and are stored only as hashes.
  - Reusing a rotated refresh token revokes the whole session.
- **Clean Architecture with CQRS.**
  - [Mediator](https://github.com/martinothamar/Mediator) uses a source generator and an MIT license; MediatR became commercial.
  - FluentValidation runs as a pipeline behavior.
  - Errors are RFC 9457 problem details, with messages in Spanish.
  - Rate limiting protects login and registration.
- **Granular RBAC.**
  - Owner, Admin, Agent and Customer map to 15 permissions (`tickets.view.all`, `comments.internal`, `users.manage.admins`...). Endpoints declare `.RequirePermission(...)`, backed by `perm:*` policies that also require a token of the same tenant.
  - Resource visibility is applied as a query scope: a customer only sees their own tickets, never internal notes or internal attachments. A resource the caller cannot see answers 404, exactly like one that does not exist.
  - Plan features (round-robin, shared views) answer 403 with `type: urn:deskhub:problem:plan-feature-unavailable`.
- **Ticket workflow in the domain.**
  - New → Open → Pending → Resolved → Closed, with invalid transitions rejected in Spanish (422). The first public agent reply records the first response; a customer reply reopens the ticket.
  - SLA due dates per priority, paused while Pending or Resolved and recalculated when the priority or team changes. The SLA filter is the same rule written as a SQL-translatable expression, and a test proves both agree.
  - Optimistic concurrency: two agents editing the same ticket get 409, not "last write wins".
- **Atomic activity, side effects after commit.**
  - An EF Core interceptor turns domain events into `TicketActivity` rows inside the same `SaveChanges`: if the activity cannot be written, the ticket change is not saved either.
  - After the commit (or the transaction commit), the same events are published through Mediator in a child scope bound to the tenant, ready for SignalR and notifications. A failing handler is logged and never turns a committed change into an error.
- **Round-robin assignment.** The next available agent is claimed with optimistic concurrency on the team membership, so concurrent tickets never land on the same agent twice in a row.
- **Attachments isolated per tenant.** Files live under `{AttachmentsPath}/{tenantId}/`, the type comes from an allow-list checked against the file signature (never from the client), and downloads are sent as `attachment` with `nosniff`. If saving the record fails, the stored file is deleted.

## Architecture

```mermaid
flowchart LR
    CLIENT["Client<br/>acme.localhost or X-Tenant"] --> API
    subgraph API["DeskHub.Api · ASP.NET Core 10"]
        direction TB
        MW["Tenant resolution → JWT → TenantMatch"]
        EP["Minimal APIs → Mediator (CQRS)"]
        HF["Hangfire: provisioning jobs"]
    end
    subgraph DB["SQL Server 2025 · DeskHub (contained database)"]
        CAT[("catalog + HangFire<br/>user deskhub_app")]
        TA[("tenant_acme<br/>user tenant_acme_user")]
        TB[("tenant_andina<br/>user tenant_andina_user")]
    end
    API --> CAT
    API --> TA
    API --> TB
```

A request flows through these steps:

```text
HTTP → exception handler (problem details) → Serilog → CORS → tenant resolution (subdomain / X-Tenant, cached)
     → JWT authentication → authorization (TenantMatch + perm:* policies) → rate limiter → endpoint
     → Mediator → LoggingBehavior → ValidationBehavior → handler (resource visibility as a query scope)
     → TenantDbContext (connection as tenant_{slug}_user) → SQL Server resolves the tenant's schema
     → domain events: TicketActivity in the same SaveChanges, Mediator notifications after commit
```

## Tech stack

- **Backend:**
  - .NET 10 (LTS) and ASP.NET Core Minimal APIs;
  - EF Core 10 on SQL Server 2025;
  - Mediator 3, FluentValidation 12 and Hangfire 1.8;
  - HybridCache, JWT bearer authentication, Serilog, OpenAPI and Scalar.
- **Tests:** xUnit v3 on Microsoft.Testing.Platform, AwesomeAssertions, Testcontainers (SQL Server 2025) and `WebApplicationFactory`.
- **Delivery:** Docker Compose for development, GitHub Actions CI, and NuGet Central Package Management with lock files.

## Getting started

You need the .NET 10 SDK and Docker.

```bash
git clone https://github.com/JoelJPerez/DeskHub.git
cd DeskHub

# SQL Server 2025 on localhost:14330 (on Windows use `copy` instead of `cp`)
cp .env.example .env
docker compose -f docker-compose.dev.yml up -d --wait

# Local settings
cp backend/src/DeskHub.Api/appsettings.Development.example.json backend/src/DeskHub.Api/appsettings.Development.json

dotnet run --project backend/src/DeskHub.Api --launch-profile http
```

- **Port 14330.** SQL Server is published on **14330** so it never clashes with a local SQL Server instance on 1433.
- **Password.** Keep the `sa` password alphanumeric. With symbols such as `!`, the SQL Server 2025 container crashed on startup under Docker Desktop on WSL2.
- **First start in Development.** The API bootstraps the database: it enables contained authentication, creates `DeskHub` as a contained database with its schemas and the `deskhub_app` user, installs Hangfire, and migrates the catalog and every tenant.
- **Production.** Migrations run as a deployment step: `dotnet DeskHub.Api.dll migrate`.

Open the API reference at <http://localhost:5080/scalar>, then follow these steps:

1. Register a helpdesk with `POST /api/platform/tenants`. It returns `202` with a status URL.
2. Poll `GET /api/platform/tenants/{slug}/status` until it reports `Active`.
3. Sign in with `POST /api/auth/login`, sending the header `X-Tenant: {slug}`. Browsers can use `http://{slug}.localhost:5080` instead. Tools such as curl or Postman on Windows do not resolve `*.localhost`, so the header is the way to go there.
4. Call `GET /api/me` with the access token.

Attachments are stored on disk under `Storage:AttachmentsPath` (default `App_Data/attachments`, relative to the API project, ignored by git), with a 10 MB limit per file (`Storage:MaxFileSizeMb`).

#### Example flows by role

Send `X-Tenant: {slug}` on every call and the access token of the role you are trying.

- **Admin (the Owner works too):**
  1. `POST /api/users` creates an agent (`"role": "Agent"`).
  2. `POST /api/teams` creates a team, then `POST /api/teams/{id}/members` adds the agent. `autoAssign: true` needs the Pro plan.
  3. `GET /api/settings` / `PUT /api/settings` toggle customer signup, the default team and the time zone.
- **Customer:**
  1. `POST /api/auth/register` signs up (when the tenant allows it) and returns a session.
  2. `POST /api/tickets` with `subject` and `description`.
  3. `POST /api/tickets/{id}/attachments` (multipart, field `file`) and `GET /api/tickets/{id}`: internal notes never show up.
- **Agent:**
  1. `GET /api/tickets?status=New&assignee=none&sort=-priority` for the inbox.
  2. `POST /api/tickets/{id}/assign` with `{ "assigneeId": "..." }` or `{ "auto": true }`.
  3. `POST /api/tickets/{id}/comments` with a public reply, then `{ "isInternal": true }` for a note.
  4. `POST /api/tickets/{id}/status`, `PATCH /api/tickets/{id}` (priority, tags, team) and `GET /api/tickets/{id}/activity` for the timeline.
  5. `POST /api/views` saves the current filters; `GET /api/tickets?viewId=...` applies them.

The Hangfire dashboard is at <http://localhost:5080/ops/hangfire>, behind Basic Auth with the credentials from `Hangfire:Dashboard`.

### Tests

```bash
dotnet test --solution backend/DeskHub.slnx
```

The integration tests start their own SQL Server 2025 container, so Docker must be running. They never touch the development database. Each test creates its own tenants with unique slugs.

| Suite | What it covers |
| --- | --- |
| Domain | Tenant slug rules and lifecycle, all 20 ticket status transitions, comments and first response, SLA tracking (pause, recalculation, at-risk and breach, and the SQL filter matching the in-memory rule), round-robin, user management rules, attachment rules, the 4 × 15 permission matrix |
| Application / Infrastructure | Validators (Spanish messages), activity mapping per domain event, host and header tenant resolution, credential derivation, JWT claims, password hashing |
| Architecture | Layer dependency rules, no public setters on domain entities |
| Integration · platform | Provisioning (contained user, owned schema, migrations, idempotency), engine-level isolation (error 229 across tenants and on the catalog), cross-tenant tokens (403), refresh token reuse detection, pending model changes |
| Integration · features | Customer signup (per-tenant rate limit), users, teams, settings, tickets (every filter, sort and paging edge), comments, assignment (including concurrent round-robin), attachments (round trip, signatures, internal visibility, cleanup when saving fails), saved views, the activity timeline |
| Integration · events | Activity rolls back with the ticket change, publication only after commit (and never after a rollback), a failing handler is logged without failing the request |
| Integration · access | A role × method × route matrix (401/403/404/2xx) and the API isolation suite: lists, foreign Ids (same 404 as a random Id), foreign references in bodies, numbering, attachment storage. The OpenAPI document lists every endpoint with a summary |

## Project structure

```text
backend/
  src/
    DeskHub.Domain/           entities and rules: catalog (Tenant, Plan), users, teams, tickets, SLA
    DeskHub.Application/      Features/<Feature>/ (command or query, validator, handler), behaviors, abstractions
    DeskHub.Infrastructure/   CatalogDbContext, TenantDbContext (no schema) and the domain event interceptor,
                              MultiTenancy/ (resolution, credentials, bootstrap, provisioning, migrator),
                              Identity/ (JWT, hashing), Storage/ (per-tenant attachments), Jobs/ (Hangfire)
    DeskHub.Api/              Minimal API endpoints, tenant middleware, permission policies, problem details, CLI (migrate)
  tests/                      Domain, Application, Architecture and Api.Integration test projects
docker-compose.dev.yml        SQL Server 2025 for development (port 14330)
.github/workflows/ci.yml      build, tests (with Testcontainers) and vulnerable package check
```

## Roadmap

- [x] **Sprint 1:**
  - foundations: Clean Architecture, domain model and both DbContexts with migrations;
  - schema-per-tenant with contained users, resolution and asynchronous provisioning;
  - JWT authentication bound to the tenant, with rotating refresh tokens;
  - isolation tests and CI.
- [x] **Sprint 2:**
  - tickets with CQRS, the status workflow and SLA tracking in the domain;
  - public and internal comments, attachments and the activity timeline, with domain events dispatched after commit;
  - manual and round-robin assignment, users, teams, settings and customer signup;
  - granular RBAC, saved views, the role access matrix and the full API isolation suite.
- [ ] **Sprint 3:** Angular 22 frontend (agent panel, customer portal, tenant admin) and SignalR.
- [ ] **Sprint 4:** SLA engine with background jobs and escalation, real-time notifications, plan limits and simulated billing.
- [ ] **Sprint 5:** Docker images, the full Compose stack, the CI/CD pipeline to GHCR, demo data, credential rotation, a demo video and the complete README.
