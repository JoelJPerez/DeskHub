# DeskHub

[![CI](https://github.com/JoelJPerez/DeskHub/actions/workflows/ci.yml/badge.svg)](https://github.com/JoelJPerez/DeskHub/actions/workflows/ci.yml)

Multi-tenant helpdesk SaaS. Companies (tenants) manage their customers' support tickets with agents, SLAs and real-time updates. Each tenant lives in **its own SQL Server schema**, protected by **its own database user**, so isolation is enforced by the database engine and not only by application code.

> **Status:** Sprint 1 of 5 is complete: foundations and multi-tenancy. It covers tenant registration with automatic schema provisioning, per-tenant JWT authentication and isolation tests at the engine and API level. Tickets, the Angular frontend, the SLA engine and the full DevOps pipeline come in the next sprints. See the [roadmap](#roadmap).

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
     → JWT authentication → authorization (TenantMatch) → rate limiter → endpoint
     → Mediator → LoggingBehavior → ValidationBehavior → handler
     → TenantDbContext (connection as tenant_{slug}_user) → SQL Server resolves the tenant's schema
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

The Hangfire dashboard is at <http://localhost:5080/ops/hangfire>, behind Basic Auth with the credentials from `Hangfire:Dashboard`.

### Tests

```bash
dotnet test --solution backend/DeskHub.slnx
```

The integration tests start their own SQL Server 2025 container, so Docker must be running. They never touch the development database. Each test creates its own tenants with unique slugs.

| Suite | What it covers |
| --- | --- |
| Domain | Tenant slug rules and lifecycle, the ticket state machine, SLA targets, refresh token rotation, the permission matrix |
| Application / Infrastructure | Validators (Spanish messages), host and header tenant resolution, credential derivation, JWT claims, password hashing |
| Architecture | Layer dependency rules, no public setters on domain entities |
| Integration | Provisioning (contained user, owned schema, migrations, idempotency), engine-level isolation (error 229 across tenants and on the catalog), cross-tenant tokens (403), per-tenant ticket numbering, refresh token reuse detection, pending model changes |

## Project structure

```text
backend/
  src/
    DeskHub.Domain/           entities and rules: catalog (Tenant, Plan), users, teams, tickets, SLA
    DeskHub.Application/      Features/<Feature>/ (command or query, validator, handler), behaviors, abstractions
    DeskHub.Infrastructure/   CatalogDbContext, TenantDbContext (no schema), MultiTenancy/ (resolution, credentials,
                              bootstrap, provisioning, migrator), Identity/ (JWT, hashing), Jobs/ (Hangfire)
    DeskHub.Api/              Minimal API endpoints, tenant middleware, TenantMatch, problem details, CLI (migrate)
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
- [ ] **Sprint 2:** tickets with CQRS, status workflow, public and internal comments, attachments, assignment (round-robin), granular RBAC, saved views and the full isolation suite.
- [ ] **Sprint 3:** Angular 22 frontend (agent panel, customer portal, tenant admin) and SignalR.
- [ ] **Sprint 4:** SLA engine with background jobs and escalation, real-time notifications, plan limits and simulated billing.
- [ ] **Sprint 5:** Docker images, the full Compose stack, the CI/CD pipeline to GHCR, demo data, credential rotation, a demo video and the complete README.
