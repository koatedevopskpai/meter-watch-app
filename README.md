# Meter Watch

Meter Watch is a utility anomaly console for property managers. It tracks monthly electricity, gas
and water readings across a portfolio of buildings and flags any meter whose latest reading is more
than 20% above its trailing three-period average.

This is the portfolio application: React and TypeScript on the front, ASP.NET Core 8 and EF Core on
the back, PostgreSQL 16 underneath. The Azure deployment is built separately in Terraform and runs
for a short, cost-capped public demo window.

[![CI](https://github.com/koatedevopskpai/meter-watch-app/actions/workflows/ci.yml/badge.svg)](https://github.com/koatedevopskpai/meter-watch-app/actions/workflows/ci.yml)

**Demo window:** 2 to 4 December 2026. The public demo is intentionally offline after the 2026-12-04 20:23 UTC teardown; the evidence is in [phase 5](docs/evidence/phase-5/README.md) and [phase 4](docs/evidence/phase-4/README.md).

![Meter Watch console](docs/evidence/2026-11-27-phase2/desktop-console.png)

## Status

| Phase | Scope | State |
|---|---|---|
| 1 | Local application: schema, API, React console, Compose, tests | Complete |
| 2 | End-to-end tests, accessibility and responsive checks | Complete |
| 3 | Azure: VNet, private PostgreSQL, Container Apps, ACR, Key Vault, OIDC CI | Applied 2026-12-02 — 15 resources in `rg-meter-watch-demo` |
| 4 | Public read-only demo, evidence capture, teardown | Complete — 48-hour window, [evidence](docs/evidence/phase-4/README.md), scheduled teardown validated |
| 5 | MCP boundary: read tools, in-browser MCP Explorer, private chat, audit, grounding, guarded writes | Complete - [evidence](docs/evidence/phase-5/README.md); writes stay off in the public demo |

Phase 2 evidence, including the 375px capture and test results, is in
[docs/evidence/2026-11-27-phase2](docs/evidence/2026-11-27-phase2/README.md). Phase 3 records the
Terraform validation before the first apply in
[docs/evidence/2026-11-27-phase3-terraform.md](docs/evidence/2026-11-27-phase3-terraform.md).

The public demo is read-only by design. The write path is enabled locally and in end-to-end tests,
so the full preview -> confirm flow can be demonstrated without exposing an unauthenticated write
endpoint. Every write is bound to a short-lived HMAC confirmation token, requires the service key
when configured, and creates one audit event in the same transaction.

### MCP Explorer

Phase 5 adds a reviewer-facing MCP surface. The console has an **MCP Explorer** tab at `/#mcp` with:

- a live tool catalogue fetched from the MCP server,
- a click-to-run runner: clicking a read tool loads seeded arguments, runs it and scrolls to a
  human-readable result,
- the human-readable result and the JSON-RPC transcript,
- a browser-session call log,
- a disabled private-chat panel in the public demo,
- in local/private mode, a `preview_reading` -> `record_reading` flow with a one-click token handoff.

The browser calls the API gateway, which completes the MCP `initialize` lifecycle and calls the
server over JSON-RPC. The MCP server runs as an internal sidecar in the API Container App; it has no
ingress and no database credentials. The same server also supports stdio for Claude Desktop,
OpenCode and MCP Inspector. A raw stdio session against the live API is in
[docs/evidence/phase-5/stdio-session.md](docs/evidence/phase-5/stdio-session.md).

Local stack:

```powershell
docker compose up -d --build
# Console:     http://localhost:5173
# MCP Explorer: http://localhost:5173/#mcp
```

Private chat is opt-in and server-side only. The browser never receives the key:

```powershell
$env:OPENAI_API_KEY = "<your key>"
$env:LLMCHAT_ENABLED = "true"
# Optional OpenAI-compatible endpoint/model:
# $env:OPENAI_BASE_URL = "https://api.openai.com/v1"
# $env:OPENAI_MODEL = "gpt-4o-mini"
docker compose up -d --build api
```

The public Azure demo keeps `LlmChat__Enabled=false`; it never asks a reviewer for a key and never
spends model tokens. The deterministic runner is the reviewer path.

Private chat can require a service key as well:

```powershell
$env:METERWATCH_REQUIRE_CHAT_KEY = "true"
$env:METERWATCH_CHAT_KEY = "<shared private-mode key>"
```

The chat answer is a validated JSON contract: `message`, `abstain`, `sources`, `stopReason` and the
tool trace. The service abstains when no successful tool result supports an answer, extracts sources
from the tool data rather than trusting the model, retries transient provider failures, and uses a
database-backed daily budget shared across replicas.

Chat only offers and executes the five read tools, even when writes are enabled; a hallucinated
`preview_reading` or `record_reading` call is refused at the execution boundary. It keeps the newest
eight messages, treats unparseable tool arguments as `invalid_arguments`, and returns `429` with
`Retry-After` when the daily budget is exhausted.

Grounding is structural: an answer is accepted when at least one tool call succeeded, and `sources`
lists the entities from those results. It does not verify that every number in the answer matches
tool output, and it does not know which sources the answer actually cited. The daily budget counts
chat requests, not provider turns or tokens, so it is a request cap rather than a hard cost cap.

## Architecture

```text
Browser
  │
  ▼
nginx  ── static React build
  │
  ├── /            → index.html (SPA fallback)
  └── /api, /health → ASP.NET Core Minimal API
                        │
                        ▼
                   EF Core / Npgsql
                        │
                        ▼
                   PostgreSQL 16
```

Locally the same three containers run under Docker Compose. During development the React app can
also run under Vite with a proxy to the API, which keeps hot reload fast.

### Data model

```mermaid
erDiagram
    PROPERTIES ||--o{ METERS : has
    METERS ||--o{ METER_READINGS : records

    PROPERTIES {
        uuid id PK
        text name
        text address_line1
        text postcode
        text time_zone_id
        timestamptz created_at
    }

    METERS {
        uuid id PK
        uuid property_id FK
        text serial_number UK
        int utility_type
        text unit
        date installed_on
    }

    METER_READINGS {
        uuid id PK
        uuid meter_id FK
        date reading_date
        numeric value
        int source
        timestamptz recorded_at
    }
```

Constraints that matter:

- `meters.serial_number` is globally unique.
- `meter_readings (meter_id, reading_date)` is unique, so a period can only be recorded once.
- `meter_readings.value > 0` is enforced by the database as well as the API.
- Deleting a property cascades to its meters and readings.
- `audit_events` is append-only. `idempotency_key` is unique when present, so a confirmation token
  cannot create two readings.
- `chat_budget (day, used)` is the shared daily chat counter.

## API

| Method | Route | Purpose |
|---|---|---|
| `GET` | `/health/live` | Process liveness, no database call |
| `GET` | `/health/ready` | Readiness, includes a PostgreSQL round trip |
| `GET` | `/api/config` | Client feature flags (writes enabled, environment) |
| `GET` | `/api/properties` | Properties with meter counts |
| `GET` | `/api/properties/{id}` | Property, meters, latest and previous reading |
| `GET` | `/api/meters/{id}/readings?take=12` | Readings, newest first, capped at 120 |
| `POST` | `/api/meters/{id}/readings/preview` | Validate a reading and issue a short-lived confirmation token |
| `POST` | `/api/meters/{id}/readings` | Commit a previewed reading using only the confirmation token |
| `GET` | `/api/anomalies?threshold=0.2` | Meters above their trailing baseline |
| `GET` | `/api/audit/events?entityId=` | Capped audit trail; private/operator surface |
| `GET` | `/api/mcp/tools` | MCP catalogue with schemas and annotations |
| `POST` | `/api/mcp/tools/{name}/invoke` | Allowlisted MCP tool call with transcript and audit |
| `POST` | `/api/mcp/chat` | Private-mode chat over read-only MCP tools |

Swagger UI is available at `http://localhost:8080/swagger` in Development.

Errors use RFC 7807 Problem Details. A duplicate reading returns `409`, an invalid preview returns
`200` with `valid=false` and field errors, a tampered token returns `400`, an expired token returns
`410`, a missing meter returns `404`, a missing service key returns `401`, and writes on the public
demo return `403`.

### Guarded writes

`POST /api/meters/{id}/readings` no longer accepts a raw date and value. The caller must first call
`preview`, which validates the reading, checks the duplicate period and returns a token:

```json
{
  "valid": true,
  "duplicate": false,
  "previousReading": 1880,
  "projectedChangePercent": 166.0,
  "proposalId": "…",
  "confirmationToken": "<payload>.<signature>",
  "expiresAt": "2026-12-03T15:05:00Z"
}
```

The token is HMAC-SHA256 signed with `Features:ConfirmationSigningKey`, expires after five minutes,
is bound to the exact meter, date, value and source, and is idempotent: replaying it returns the
original result. `record_reading` takes only the token, so the model cannot change a value between
preview and write. The audit row uses the proposal id as its idempotency key; replaying the same
token returns the original reading instead of creating a duplicate. A write and its audit row are
saved in one transaction.

Local writes require the signing key. Compose supplies a development key; a private deployment must
set `METERWATCH_CONFIRMATION_KEY` or `Features:ConfirmationSigningKey` from a secret store.

The browser Explorer has a second gate, `Features:ExplorerWritesEnabled` (default false). Even when
writes are enabled for a private API or MCP client, the Explorer does not list or invoke
`preview_reading`/`record_reading` unless this gate is explicitly on. The public demo and the demo
Terraform keep writes off. Without the explicit `Features:AllowUnsafeLocalOverrides` flag, the API refuses to start if
`Features:WritesEnabled=true` and `Features:RequireWriteKey=false`, and the Terraform variable
validation rejects `writes_enabled=true`.

Do not enable `ExplorerWritesEnabled` on a publicly reachable web tier. The local nginx proxy injects
the write key for the private write flow, which is an operator convenience, not user authentication.
`Features:ProxyWriteKeyEnabled` records that this injection is active; the API refuses to start with
it set unless `Features:AllowUnsafeLocalOverrides` is true. Nginx marks proxied writes with `X-Proxy-Write-Key`; the API
rejects that marker when the flag is off. The Development appsettings file does not set the override
and is excluded from the container image, so naming a deployment `Development` does not load it.
`dotnet run` gets the override from `launchSettings.json`; Compose sets the environment variable
explicitly.

### Anomaly rule

For each meter, the latest reading is compared with the mean of the previous three readings:

```text
change = (latest - mean(previous up to 3)) / mean(previous up to 3)
flag when change > 0.20
```

At least two readings are required. A zero baseline is ignored. The rule is deterministic and unit
tested; a production system would replace it with a seasonal or weather-normalised model behind the
same `AnomalyDetector` seam.

## Run it locally

### Full stack

```bash
docker compose up --build
```

- Web console: <http://localhost:5173>
- API: <http://localhost:8080>
- Swagger: <http://localhost:8080/swagger>

The API container applies the EF Core migration and seeds the demo portfolio on first start.

PostgreSQL is published on host port **5434**, not 5432, to avoid clashing with a PostgreSQL
instance already installed on the host. Inside the Compose network the API still uses `db:5432`.

The `localdev` database password is a local-only credential for a container published on localhost.
It is not a secret and is not used in Azure. Compose binds every published port to `127.0.0.1`, so
the database, API and MCP bridge are not exposed on the LAN.

The base `appsettings.json` has no connection string. Local `dotnet run` reads it from
`appsettings.Development.json`; Compose and Azure supply it through configuration/secrets. A
non-local deployment without `ConnectionStrings__MeterWatch` now fails at startup instead of silently
trying localhost.

If `npm ci` fails on Windows with `EPERM` on `napi-windows-process-start-time`, stop the running
`npm run dev`/Vite process first. The dev server holds that native module and `npm ci` cannot
unlink it.

### Development loop

```bash
docker compose up -d db
dotnet run --project api/MeterWatch.Api          # http://localhost:5080
cd web && npm install && npm run dev             # http://localhost:5173
```

Vite proxies `/api` and `/health` to port 5080. `appsettings.Development.json` enables migrations,
seeding and writes.

### Tests

```bash
dotnet test
cd web && npm test
cd tests/e2e && npm install && npx playwright install chromium && npm test

# Eval harness: fixture replay, no model key or network
dotnet run --project evals/MeterWatch.Evals -c Release -- --mode replay
```

The API suite has 105 tests: detector unit tests plus integration tests that start a disposable
PostgreSQL 16 container with Testcontainers, apply the real migration, seed the real data and boot
the real HTTP pipeline. They cover preview, record, token tamper/expiry, idempotent replay, audit,
service-key auth, chat auth, rate limiting and the persistent budget. The MCP server has 23 protocol
and transport tests, including the guarded preview -> record flow and error mapping. The chat suite
covers malformed provider output, invalid answer JSON, abstention, sources, tool denial, redaction,
timeout, retry exhaustion, cancellation, budget and tool-call limits. The React suite has 24 tests
covering formatting, the anomaly panel, the meter card rule, the write form, the MCP Explorer and
the nginx header template.

The eval harness has 15 tests and an 8-case fixture set covering portfolio lookups, anomalies,
meter history, an unknown meter, a write refusal and prompt injection. Replay mode scores the
committed fixtures and runs in CI; live mode calls the private chat endpoint, captures each tool
result and scores the answer against an oracle read from the REST API. See
[docs/plans/phase-6-evals.md](docs/plans/phase-6-evals.md). The fixtures are synthetic: they prove
the scorer, not model quality. A 3-run live baseline on gpt-4o-mini scored 4/8 each time; see
[docs/evidence/phase-6/live-baseline.md](docs/evidence/phase-6/live-baseline.md).

The Playwright suite runs every scenario twice, once at desktop size and once at 375px, for 32 live checks (28 passed, 4 skipped).
With writes enabled locally the suite is 32 passed and 4 skipped (36 checks). It builds and starts the Compose stack, waits for readiness, exercises the real
preview -> confirm write form, asserts no horizontal overflow, and runs axe-core against the console
and the open write form. It requires Docker and cleans up any manual readings before and after the
run.

Terraform is validated without Azure credentials:

```bash
terraform -chdir=infra/terraform/environments/demo init -backend=false
terraform -chdir=infra/terraform/environments/demo validate
```

### Operational controls

- PR CI runs the .NET, web, Terraform, Playwright e2e, CodeQL and secret-scan gates, pins every
  action to a commit SHA, audits NuGet packages, checks that images run as non-root, and scans the
  API, MCP and web images with Trivy at `CRITICAL,HIGH` severity.
- The whole `/api` surface has a coarse fixed-window rate limit. `ForwardedHeaders` has
  `ForwardLimit=null` and trusts `X-Forwarded-For` only from the configured private proxy networks,
  including the Azure CGNAT range (`100.64.0.0/10`), so the key is the real client address rather
  than the shared ingress/nginx peer. The MCP gateway has a stricter per-client limit. The limiter
  is in-memory per replica; a distributed limiter is future work.
- The audit actor and correlation id are server-assigned. Caller-supplied `X-Actor` and
  `X-Correlation-Id` are ignored; `X-Client` is only a channel label set by the sidecar or
  overwritten by nginx. The web proxy strips any key from `/api/audit/`.
- Every Explorer, chat and direct sidecar tool call writes an audit event with actor, tool, argument
  hash, status, latency and correlation id. The audit read endpoint is private/operator-only.
- The private chat endpoint can require a service key, has an explicit request timeout, retries
  transient provider failures, and records an explicit stop reason.
- The daily chat budget is a shared PostgreSQL row, not a process counter.
- Kestrel caps request bodies at 64 KB; the chat handler also keeps only the newest eight messages.
- Terraform creates 5xx and latency metric alerts when `BUDGET_CONTACT_EMAIL` or `ALERT_EMAIL` is set.
- The API, MCP and web images run as non-root. Compose publishes its ports on loopback only.
- Previews reject values that cannot be stored exactly in `numeric(18,3)` (more than three decimal
  places or above the column maximum).
- The API uses a least-privilege `meterwatch_app` runtime role; only the bootstrap job uses the
  admin login. `audit_events` is SELECT/INSERT only for the runtime, with an explicit UPDATE/DELETE
  revoke. See [ADR 0005](docs/adr/0005-database-runtime-role.md).
- The web tier sends a strict same-origin Content-Security-Policy (`default-src 'self'`, no
  `unsafe-inline`/`unsafe-eval`, `frame-ancestors 'none'`), `X-Content-Type-Options: nosniff`,
  `X-Frame-Options: DENY`, `Referrer-Policy: no-referrer`, a permissions policy and HSTS. Headers
  apply with `always`, so error responses keep them; nginx hides its version.
- The short incident runbook is [docs/runbooks/incident-response.md](docs/runbooks/incident-response.md).

### Dependency policy

- EF Core and Npgsql provider majors are pinned to the .NET 8 line; EF Core 9+ requires .NET 9+.
- Other NuGet majors are proposed by Dependabot and gated by CI. Swashbuckle is the exception: the
  11.x line needs a Microsoft.OpenApi 2 migration, so the major is ignored until that is scheduled.
  The test stack is grouped into one PR.
- Docker base-image and npm majors are reviewed with the runtime/UI upgrade; minor and patch updates
  stay automated.
- Major upgrades are not merged on a green Dependabot check alone; they need the full API, web, e2e,
  Terraform and container-scan gates.

## Demo data

| Property | Meters | Flagged |
|---|---|---|
| Northgate Court | Electricity E-1001, Gas G-2001, Water W-3001 | E-1001, +30.9% |
| Riverside Wharf | Electricity E-1002, Water W-3002 | W-3002, +23.1% |
| Elm House | Electricity E-1003, Gas G-2003 | None |

Each meter has twelve monthly readings ending in the current month. Two meters end on a deliberate
spike so the anomaly view is populated on first load.

## Deploy to Azure

The Terraform is the deploy path. The 2 to 4 December demo was applied from it; the state storage
account and GitHub OIDC identity remain. The demo resource group is torn down after the 48-hour
window (2026-12-04 20:23 UTC).

### What gets created

```text
rg-meter-watch-demo
├── VNet 10.20.0.0/16
│   ├── snet-container-apps 10.20.0.0/23   delegated to Microsoft.App/environments
│   └── snet-private-endpoints 10.20.2.0/24
├── Container Apps environment
│   ├── ca-...-web   public HTTPS, nginx, proxies /api internally
│   └── ca-...-api   internal ingress only
├── Container Apps Job  bootstrap: create database, migrate, seed
├── PostgreSQL 16 Flexible Server B1ms 32 GB, public access disabled
│   └── private endpoint + privatelink.postgres.database.azure.com
├── ACR Basic, admin disabled
├── user-assigned identity  AcrPull + Key Vault Secrets User
├── Key Vault  PostgreSQL password and connection string
├── Log Analytics + Application Insights
├── optional 5xx and latency metric alerts with an email action group
└── optional monthly budget with 80% and 100% alerts
```

The public API runs with `Features:WritesEnabled=false`. The browser can read; it cannot write.

### One-time bootstrap

Completed on 30 November 2026. The script created the state storage account, the Entra application,
federated credentials for `main`, pull requests and the `demo` environment, and the role assignments.
It is idempotent: reruns reuse the existing state account and container and remove legacy credentials.

Prerequisites: an Azure subscription, `az login`, and permission to create an app registration and
role assignments. The script creates the state storage account, the Entra application, federated
credentials for `main`, pull requests and the `demo` environment, and `backend.tf`.

```powershell
./scripts/bootstrap-azure.ps1 -GitHubRepo koatedevopskpai/meter-watch-app
```

It prints the GitHub settings to add:

| Kind | Name |
|---|---|
| Secret | `AZURE_CLIENT_ID` |
| Secret | `AZURE_TENANT_ID` |
| Secret | `AZURE_SUBSCRIPTION_ID` |
| Variable | `TF_STATE_RESOURCE_GROUP` |
| Variable | `TF_STATE_STORAGE_ACCOUNT` |
| Variable | `TF_STATE_CONTAINER` |
| Variable | `BUDGET_CONTACT_EMAIL` |

The script grants `Contributor` and `User Access Administrator` at subscription scope because
Terraform creates role assignments. Use a dedicated demo subscription rather than a shared one.

### Deploy, plan and destroy

Run the **azure-demo** workflow manually:

- `plan` — Terraform plan only.
- `deploy` — targeted apply for the resource group and ACR, `az acr build` for both images tagged
  with the commit SHA, full apply, then the bootstrap job. It prints the public URL and the
  scheduled teardown time.
- `destroy` — `terraform destroy` for the whole demo.

The deploy also creates an Azure Automation one-time schedule that deletes the demo resource group
48 hours after the apply. The timestamp is a Terraform output:

```powershell
terraform -chdir=infra/terraform/environments/demo output -raw teardown_at
```

The two-pass deploy exists because images cannot be pushed before the registry exists. The workflow
never stores a cloud credential: GitHub exchanges an OIDC token for a short-lived Azure token.

The phase 4 runbook is [docs/plans/phase-4-demo-window.md](docs/plans/phase-4-demo-window.md).
The local equivalents are:

| Script | Purpose |
|---|---|
| `scripts/azure-demo-preflight.ps1` | Read-only checks: login, roles, providers, Terraform, state, git |
| `scripts/azure-demo-up.ps1` | Targeted apply, ACR builds, full apply, bootstrap job, smoke verify |
| `scripts/azure-demo-verify.ps1` | HTTPS, health, read-only, private database and evidence report |
| `scripts/azure-demo-down.ps1` | Delete the demo resource group, the teardown account, and optionally purge the vault |

The live read-only browser suite is:

```powershell
cd tests/e2e
$env:E2E_BASE_URL = "https://<web-fqdn>"
npm run test:demo
```

Manual teardown, if the workflow is unavailable:

```powershell
./scripts/azure-demo-down.ps1 -KeyVaultName kv-mw-demo-xxxxxx
```

The Terraform state storage account is separate and intentionally survives teardown. The scheduled
teardown account lives in the state resource group and is removed by the script or by
`terraform destroy`.

### Two-day cost

| Item | Estimate |
|---|---|
| Container Apps, scale-to-zero | $1–2 |
| PostgreSQL B1ms + 32 GB, 48 hours | ~$1.20 |
| Private endpoint + private DNS, 48 hours | ~$0.60 |
| ACR Basic, prorated | ~$0.35 |
| Key Vault, Log Analytics, App Insights | $0.50–1 |
| **Total** | **~$4–6** |

Up to roughly $17 if ACR bills a full month or a NAT gateway is added. The budget resource defaults
to $20 with alerts at 80% and 100%. The 48-hour teardown caps the recurring daily cost.

### Deliberate limits

- ACR and Key Vault keep public endpoints; private endpoints for both would add fixed cost.
- No NAT gateway, so outbound IPs are not stable.
- Single region, no zone redundancy, seven-day backups, no disaster recovery.
- Terraform state contains the generated PostgreSQL password. The state account is private and
  role-based, but customer-managed keys are out of scope.
- The public demo is read-only and unauthenticated. Authentication and tenancy are future work.

See [docs/adr/0002-azure-demo-architecture.md](docs/adr/0002-azure-demo-architecture.md).

## Layout

```text
meter-watch-app/
  api/
    MeterWatch.Api/            Minimal API, domain, EF Core, migration, seeder, bootstrap mode
    MeterWatch.Api.Tests/      Detector unit tests + Testcontainers integration tests
  web/                         React + TypeScript + Vite console, nginx template
  mcp/MeterWatch.Mcp/          .NET 8 MCP server (stdio + internal JSON-RPC HTTP)
  mcp/MeterWatch.Mcp.Tests/    Protocol, schema and stdio transport tests
  evals/                       .NET eval harness (fixtures, replay, live runner)
  investigator/                Python Investigator scaffold (contract, case store, gateway client)
  tests/e2e/                   Playwright console, write, a11y and responsive checks
  infra/terraform/environments/demo/
                               VNet, private PostgreSQL, Container Apps, ACR, Key Vault
  scripts/                     Azure bootstrap and teardown
  .github/workflows/           CI plus OIDC plan, deploy and destroy
  docs/adr/                    Architecture decision records
  docs/plans/                  Forward plans, including the phase 5 MCP boundary
  docs/evidence/               Dated test and demo evidence
  docker-compose.yml           PostgreSQL + API + nginx-served React build
  MeterWatch.sln
```

## Design decisions

- **Product-first repository name.** The app is Meter Watch; Azure is a deployment target, not the
  product. Host details belong in the README and Terraform, not the repository name.
- **Read-only public demo.** An unauthenticated write endpoint on a public URL is a liability.
  `Features:WritesEnabled` is `false` by default, `true` in Development and Compose, and covered by
  an integration test that asserts `403`.
- **Database-enforced invariants.** Unique period per meter, positive values and foreign keys are
  enforced in PostgreSQL, not only in application code.
- **Date-based periods.** `DateOnly` avoids timezone drift for billing months. Event timestamps use
  `DateTimeOffset` and `timestamptz`.
- **Health split.** Liveness never touches the database, so a database outage does not cause a
  container restart loop. Readiness proves the connection.
- **TimeProvider.** The write path and seeder take `TimeProvider` rather than reading the clock
  directly, which keeps date validation testable.
- **Private data plane.** PostgreSQL has no public endpoint. The API uses internal ingress only and
  the public web app proxies to it, so the database is reachable only from the Container Apps
  subnet.
- **No stored cloud credentials.** GitHub Actions uses OIDC, and the apps use a user-assigned
  managed identity for ACR and Key Vault. No registry password or database password is a plain
  environment variable in the app definition.
- **Bootstrap as a job.** Database creation, migration and seeding run in a Container Apps Job
  inside the VNet, not from a laptop and not automatically on every API start.
- **Two-pass deploy.** The registry must exist before images can be pushed, so the workflow creates
  the resource group and ACR first, builds both images with ACR Tasks, then applies the rest.
- **Cost-shaped runtime.** Both apps scale to zero, the database is the smallest flexible SKU, logs
  are capped at 1 GB per day, and the whole demo is one resource group.
- **No auth in the local phase.** Authentication and tenancy arrive with a future phase. Until then
  the public surface is read-only and the local surface is bound to the developer machine.

See [docs/adr/0001-read-only-public-demo.md](docs/adr/0001-read-only-public-demo.md).

## Production gaps

Deliberately out of scope for the portfolio window:

- Named-user authentication, authorisation, RBAC and per-landlord tenant isolation.
- A persisted proposal/approval record with an assignee and an approval screen.
- CSV import pipeline for real meter readings.
- WAF, trusted per-client edge limits and request-size limits.
- Seasonal/weather-normalised anomaly detection with backtesting.
- Private endpoints for ACR and Key Vault, NAT for stable egress, custom domain and WAF.
- Backup and point-in-time-restore policy with a tested restore.
- UI copy and the meter-card highlight still assume a 20% threshold, and the card rule differs from
  the anomaly rule; see [web-review.md](docs/evidence/phase-5/web-review.md).
- Database-connection alerts and log retention tuning.
- Moving the generated database password out of Terraform state with write-only arguments.
