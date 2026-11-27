# Phase 5 plan: Meter Watch MCP boundary

- Status: Planned, not started
- Depends on: phase 4 (Azure demo and teardown) being complete
- Owner: Koate
- Design principle: narrow, typed, safe actions over unrestricted data access

## 1. Goal

Expose Meter Watch to an AI client through a small MCP server that is useful, demonstrable and
defensible in review. The server is a **thin adapter over the HTTP API**, not a second application
and never a direct database client.

The portfolio claim is not "I added MCP". It is:

> I treated the agent as an untrusted client: read-only by default, scoped writes, preview and
> confirmation, idempotency, audit, and no database credentials in the tool process.

## 2. Scope

### 5A — the shippable increment

- Six read tools: properties, meters, usage, abnormal use, portfolio summary, and meter detail.
- One guarded write flow: `preview_reading` → `record_reading` using a signed confirmation token.
- One report tool: deterministic monthly totals plus coverage, with commentary left to the model.
- API additions for usage, portfolio summary, preview, monthly report and audit.
- A local service write key, so the MCP process is not automatically trusted just because it can
  reach the API.
- Tests, a sanitised session transcript and README documentation.

### 5B — operational depth, separate decision

- Per-meter rules with effective dates and rule versions.
- Reading status: provisional, approved, estimated.
- Review tasks with assignment and closure.
- Real user identity and authorisation.

5B is not required to ship 5A, but the report and task stories are weaker without it. Do not claim
"approved data" or "assigned tasks" until 5B exists.

### Non-goals

- A public remote MCP endpoint.
- OAuth or multi-tenant authorisation in 5A.
- Changing thresholds through a tool.
- Arbitrary SQL, shell or Azure CLI execution.
- Duplicating the REST API as thirty CRUD tools.
- Letting the model trigger business-critical automation on its own.

## 3. Boundary and architecture

```text
MCP client (OpenCode, Claude Desktop, Inspector)
        │ stdio
        ▼
meter-watch-mcp  ── HTTP + X-Api-Key ──►  Meter Watch API  ──►  PostgreSQL
        │                                      │
        └── no database credentials            └── validation, rules, audit
```

Rules:

- The MCP server holds an API URL and a write key. It never holds a connection string.
- All validation, anomaly logic, token verification and audit live in the API.
- The MCP server maps Problem Details to structured tool errors; it does not reimplement rules.
- Stdout is reserved for the MCP protocol. Logs go to stderr.
- Read tools are paginated and capped. No tool returns an unbounded table.

## 4. Tool surface

Tool names use `properties` to match the API and UI. "Site" remains the human-facing synonym in
prompts and documentation.

### Read tools

| Tool | Input | Output |
|---|---|---|
| `list_properties` | `query?` | id, name, address, postcode, meter count |
| `list_meters` | `propertyId?`, `utility?` | id, serial, utility, unit, latest reading and date |
| `get_meter` | `meterId` | meter, latest and previous reading, installed date, current rule |
| `check_usage` | `meterId`, `period` (`YYYY-MM`) | current, previous, change %, baseline, threshold, rule version, status |
| `find_abnormal_use` | `propertyId?`, `utility?` | flagged meters, change %, baseline, rule version, reading date |
| `get_portfolio_summary` | `period` | per-property and per-utility totals, coverage, anomaly count |

`check_usage` status values: `within_threshold`, `above_threshold`, `insufficient_history`.
No threshold override argument in 5A. In 5A the rule is the existing global 20% over a trailing
three-period average, identified as `global-v1`. Per-meter rules are 5B.

### Write flow

| Tool | Input | Output |
|---|---|---|
| `preview_reading` | `meterId`, `readingDate`, `value`, `source?` | resolved meter, duplicate flag, validation errors, previous reading, projected change, `confirmationToken`, `expiresAt` |
| `record_reading` | `confirmationToken` | created reading, audit id |

`record_reading` takes **only the token**. The meter, period, value and source are inside the signed
payload, so the model cannot change a value between preview and write. To change anything, call
`preview_reading` again.

### Report

| Tool | Input | Output |
|---|---|---|
| `generate_monthly_report` | `propertyId`, `period`, `format` (`markdown` or `json`) | deterministic totals, coverage, per-meter status, anomalies, commentary sections |

Totals are computed in code. The model may write commentary; it may not invent numbers. In 5A,
reading status is reported as `imported` or `manual`; "approved" and "estimated" arrive with 5B.

### Resources

- `meterwatch://properties`
- `meterwatch://properties/{id}`
- `meterwatch://meters/{id}/readings`
- `meterwatch://portfolio/{period}`
- `meterwatch://reports/{propertyId}/{period}`

### Prompts

- `triage-abnormal-use` — rank flagged meters and suggest the next check.
- `monthly-report-commentary` — write commentary over supplied, computed figures.
- `reading-exception-review` — explain why a preview was rejected.

### Tool annotations

Every tool declares `readOnlyHint`, `destructiveHint`, `idempotentHint` and `openWorldHint`.
`preview_reading` is read-only. `record_reading` is destructive and non-idempotent at the protocol
level, even though the database rejects duplicate periods.

## 5. API additions

| Method | Route | Purpose |
|---|---|---|
| `GET` | `/api/meters/{id}/usage?period=YYYY-MM` | Usage, baseline, threshold, rule version |
| `GET` | `/api/portfolio/summary?period=YYYY-MM` | Portfolio totals, coverage, anomalies |
| `POST` | `/api/meters/{id}/readings/preview` | Validate and issue a confirmation token |
| `POST` | `/api/meters/{id}/readings` | Existing write, extended to require a token and key |
| `GET` | `/api/reports/monthly?propertyId=&period=` | Structured report data |
| `GET` | `/api/audit/events?entityId=` | Audit trail for evidence, key-protected |

### Preview and confirmation

Request:

```json
{
  "readingDate": "2026-11-27",
  "value": 5000,
  "source": "Manual"
}
```

Response:

```json
{
  "valid": true,
  "errors": [],
  "meter": { "id": "...", "serialNumber": "E-1003", "unit": "kWh" },
  "duplicate": false,
  "previousReading": 1880,
  "projectedChangePercent": 166.0,
  "confirmationToken": "<payload>.<signature>",
  "expiresAt": "2026-11-27T17:25:00Z"
}
```

Token design:

- Canonical payload: meter id, reading date, value, source, issued-at, expiry, token id.
- Decimals are canonicalised with invariant culture before signing.
- HMAC-SHA256 with `Features:ConfirmationSigningKey`; base64url payload and signature.
- Five-minute expiry, single meter, single period.
- The API verifies signature, expiry, meter and period on write.
- Replay inside the window is bounded by the unique `(meter_id, reading_date)` constraint.
- The audit event records the token id.

The signing key lives in user-secrets locally and Key Vault in Azure. It is never logged.

### Write key

Add `Features:RequireWriteKey` and `Features:WriteApiKey`.

- When enabled, write and audit endpoints require `X-Api-Key`.
- The MCP server reads `METERWATCH_API_KEY`.
- The local web container injects the key at the nginx proxy, so the browser never holds it.
- The React form adopts the same preview → record sequence, so there is one write path. Existing
  end-to-end tests are updated to cover the extra step.
- In the plain `dotnet run` + Vite loop the key requirement stays off; the Compose and MCP profiles
  enable it. This keeps the day-to-day development loop simple without weakening the MCP demo.
- The public Azure demo keeps `Features:WritesEnabled=false`; the key is irrelevant there.
- This is a **service boundary**, not user authentication. Say so in the README.

### Audit

New table:

```text
audit_events
  id                uuid primary key
  occurred_at       timestamptz not null
  actor             text not null          -- mcp, web, seed
  action            text not null          -- reading.created
  entity_type       text not null
  entity_id         uuid not null
  before            jsonb
  after             jsonb
  idempotency_key   text
  source            text not null          -- mcp, ui
  correlation_id    text
```

A write and its audit row are saved in one transaction. Audit reads are key-protected and capped.

## 6. MCP server

### Project

```text
mcp/
  MeterWatch.Mcp/            .NET 8 console app, stdio transport
    Program.cs
    MeterWatchApiClient.cs
    Tools/PropertyTools.cs
    Tools/MeterTools.cs
    Tools/ReadingTools.cs
    Tools/ReportTools.cs
    Contracts/
  MeterWatch.Mcp.Tests/      Tool contract and error-mapping tests
```

Use the official C# MCP SDK (`ModelContextProtocol`), pinned to an exact version at implementation
time. Add both projects to `MeterWatch.sln`.

### Configuration

| Variable | Purpose |
|---|---|
| `METERWATCH_API_URL` | `http://localhost:5080` locally |
| `METERWATCH_API_KEY` | Write key; required only for write tools |
| `METERWATCH_ACTOR` | Audit actor, for example `mcp-local` |

Client configuration example:

```json
{
  "mcpServers": {
    "meter-watch": {
      "command": "dotnet",
      "args": ["run", "--project", "mcp/MeterWatch.Mcp"],
      "env": {
        "METERWATCH_API_URL": "http://localhost:5080",
        "METERWATCH_API_KEY": "local-dev-write-key",
        "METERWATCH_ACTOR": "mcp-local"
      }
    }
  }
}
```

### Error mapping

| API response | Tool error code |
|---|---|
| `400` validation | `validation_failed` with field errors |
| `401` missing or bad key | `unauthorized` |
| `403` writes disabled | `writes_disabled` |
| `404` unknown meter | `meter_not_found` |
| `409` duplicate period | `duplicate_reading` |
| `5xx` or timeout | `api_unavailable` |

Errors are returned as structured content, not thrown stack traces. No secrets, headers or
connection strings appear in tool output.

### Output discipline

- `list_meters` caps at 100 rows and supports a property filter.
- `get_meter` returns the last 12 readings, not all history.
- `find_abnormal_use` caps at 50 meters, worst first.
- Report JSON is capped to one property and one period.
- Every list response includes `truncated: true|false`.

## 7. Test plan

### API

- Preview rejects a duplicate period, a future date, a non-positive value and a date before
  installation.
- Preview issues a token; a tampered payload, wrong meter, expired token and missing signature are
  rejected.
- Record with a valid token creates the reading and one audit event.
- Record without the key returns `401` when the key is required.
- Record with writes disabled returns `403`.
- A second record for the same period returns `409` and does not create a second audit event.
- Usage and portfolio summary handle a month with missing readings.

### MCP

- Tool schemas snapshot: names, required fields, annotations.
- API Problem Details map to the documented error codes.
- `preview_reading` followed by `record_reading` succeeds against a stub API.
- `record_reading` cannot be called without a token.
- Row caps and `truncated` behaviour.
- Tool output contains no `Host=`, `Password=` or API key.
- Stdout stays clean; logs go to stderr.

### Evidence

- A sanitised transcript showing:
  1. `find_abnormal_use` against the seeded data,
  2. `check_usage` for one meter,
  3. a rejected duplicate,
  4. a preview and confirmed write,
  5. the audit event.
- `dotnet test` output including the MCP tests.
- The exact MCP client configuration used.

## 8. Milestones

| Step | Work | Exit criteria |
|---|---|---|
| 5.0 | This plan and ADR 0003 | Reviewed |
| 5.1 | Usage, portfolio summary, report endpoints + tests | `dotnet test` green |
| 5.2 | Preview token, write key, audit table + tests | Tamper and replay tests green |
| 5.3 | MCP server and tool tests | Tools listed by MCP Inspector |
| 5.4 | Evidence, README, client config | Transcript and setup reproduced from a clean shell |
| 5B | Rules, reading status, tasks, identity | Separate decision after 5A |

## 9. Acceptance criteria

- The MCP process has no database credentials.
- `dotnet test` covers the new API and MCP behaviour.
- A read query returns real seeded data.
- A duplicate reading is rejected with `duplicate_reading`.
- A tampered or expired confirmation token is rejected.
- A confirmed write creates exactly one reading and one audit event.
- With writes disabled, the write tool returns `writes_disabled`.
- The README explains the boundary and the local setup in under five minutes.
- No secret appears in tool output, logs or the evidence transcript.

## 10. Risks

| Risk | Mitigation |
|---|---|
| MCP SDK churn | Pin the exact package version; keep the server thin |
| Scope creep into rules and tasks | 5A ships on the current global rule; 5B is separate |
| "Security theatre" criticism | Be explicit: service key is not user auth; no public endpoint |
| Report overclaiming | Compute totals server-side; label coverage and status honestly |
| Demo drift | Deterministic seed, reset script, transcript captured from a clean run |
| HMAC key mishandling | User-secrets locally, Key Vault in Azure, never logged |
| Reviewers cannot run it | One-command setup, client config example, recorded transcript |

## 11. What not to build

- `run_sql`, `run_shell`, `run_az`.
- `set_threshold` or any rule mutation.
- A tool that returns every reading for every meter.
- A public HTTP MCP endpoint for the demo.
- Review-task creation that only happens if the model decides to call a tool. Detection and task
  creation belong in the API, idempotently keyed on meter, period and rule version.

## 12. Phase 5B notes

5B is where the product becomes an operations tool rather than a dashboard:

- `meter_rules`: meter, threshold percent, baseline window, effective from, rule version, changed by.
- `meter_readings.status`: provisional, approved, estimated, with approval metadata.
- `review_tasks`: dedupe key `(meter_id, period, rule_version)`, status, assignee, resolution.
- Real identity for actors, so "who approved this reading" and "who created this task" have answers.

Until 5B, the MCP must not expose task assignment, threshold changes or "approved" reports.
