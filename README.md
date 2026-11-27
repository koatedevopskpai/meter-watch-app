# Meter Watch

Meter Watch is a utility anomaly console for property managers. It tracks monthly electricity, gas
and water readings across a portfolio of buildings and flags any meter whose latest reading is more
than 20% above its trailing three-period average.

This is the portfolio application: React and TypeScript on the front, ASP.NET Core 8 and EF Core on
the back, PostgreSQL 16 underneath. The Azure deployment is built separately in Terraform and runs
for a short, cost-capped public demo window.

![Meter Watch console](docs/evidence/2026-11-27-phase2/desktop-console.png)

## Status

| Phase | Scope | State |
|---|---|---|
| 1 | Local application: schema, API, React console, Compose, tests | Complete |
| 2 | End-to-end tests, accessibility and responsive checks | Complete |
| 3 | Azure: VNet, private PostgreSQL, Container Apps, ACR, Key Vault, OIDC CI | Planned |
| 4 | Public read-only demo, evidence capture, teardown | Planned |

Phase 2 evidence, including the 375px capture and test results, is in
[docs/evidence/2026-11-27-phase2](docs/evidence/2026-11-27-phase2/README.md).

The public demo is read-only by design. The write path is enabled locally and in end-to-end tests,
so the full create flow can be demonstrated without exposing an unauthenticated write endpoint.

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

## API

| Method | Route | Purpose |
|---|---|---|
| `GET` | `/health/live` | Process liveness, no database call |
| `GET` | `/health/ready` | Readiness, includes a PostgreSQL round trip |
| `GET` | `/api/config` | Client feature flags (writes enabled, environment) |
| `GET` | `/api/properties` | Properties with meter counts |
| `GET` | `/api/properties/{id}` | Property, meters, latest and previous reading |
| `GET` | `/api/meters/{id}/readings?take=12` | Readings, newest first, capped at 120 |
| `POST` | `/api/meters/{id}/readings` | Add a manual reading when writes are enabled |
| `GET` | `/api/anomalies?threshold=0.2` | Meters above their trailing baseline |

Swagger UI is available at `http://localhost:8080/swagger` in Development.

Errors use RFC 7807 Problem Details. A duplicate reading returns `409`, an invalid value or date
returns `400`, a missing meter returns `404`, and writes on the public demo return `403`.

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
```

The API suite has 20 tests: detector unit tests plus integration tests that start a disposable
PostgreSQL 16 container with Testcontainers, apply the real migration, seed the real data and boot
the real HTTP pipeline. The React suite covers formatting and the anomaly panel.

The Playwright suite runs every scenario twice, once at desktop size and once at 375px, for 20
end-to-end checks. It builds and starts the Compose stack, waits for readiness, exercises the real
write form, asserts no horizontal overflow, and runs axe-core against the console and the open write
form. It requires Docker and cleans up any manual readings before and after the run.

## Demo data

| Property | Meters | Flagged |
|---|---|---|
| Northgate Court | Electricity E-1001, Gas G-2001, Water W-3001 | E-1001, +30.9% |
| Riverside Wharf | Electricity E-1002, Water W-3002 | W-3002, +23.1% |
| Elm House | Electricity E-1003, Gas G-2003 | None |

Each meter has twelve monthly readings ending in the current month. Two meters end on a deliberate
spike so the anomaly view is populated on first load.

## Layout

```text
meter-watch-app/
  api/
    MeterWatch.Api/            Minimal API, domain, EF Core, migration, seeder
    MeterWatch.Api.Tests/      Detector unit tests + Testcontainers integration tests
  web/                         React + TypeScript + Vite console
  tests/e2e/                   Playwright console, write, a11y and responsive checks
  docs/adr/                    Architecture decision records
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
- **No auth in phase 1.** Authentication and tenancy arrive with the Azure phase. Until then the
  public surface is read-only and the local surface is bound to the developer machine.

See [docs/adr/0001-read-only-public-demo.md](docs/adr/0001-read-only-public-demo.md).

## Production gaps

Deliberately out of scope for phase 1, tracked for the Azure phase:

- Authentication, authorisation and per-landlord tenant isolation.
- Audit trail and idempotency keys for writes.
- CSV import pipeline for real meter readings.
- Rate limiting and request size limits at the edge.
- Seasonal/weather-normalised anomaly detection with backtesting.
- Azure: private PostgreSQL Flexible Server, VNet-integrated Container Apps, ACR with managed
  identity, Key Vault, Application Insights, OIDC GitHub Actions and a migrations job.
- Playwright end-to-end tests against the deployed URL and a 375px layout check.
- Backup, point-in-time restore and retention policy.
