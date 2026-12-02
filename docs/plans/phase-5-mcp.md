# Phase 5 plan: Meter Watch MCP boundary

- Status: Planned, revised for a reviewer-facing MCP Explorer
- Depends on: phase 4 (Azure demo and teardown) being complete
- Owner: Koate
- Design principle: narrow, typed, safe actions over unrestricted data access

## 1. Goal

Expose Meter Watch to an AI client through a small MCP server that is useful, demonstrable and
defensible in review. The server is a **thin adapter over the HTTP API**, not a second application
and never a direct database client.

The reviewer must be able to see and use the boundary without installing an MCP client. Phase 5
therefore also ships an **MCP Explorer** page in the console: a deterministic MCP client that lists
the tools, runs the read-only ones against seeded data, shows the JSON-RPC transcript and explains
what is deliberately unavailable in the public demo.

The portfolio claim is not "I added MCP". It is:

> I treated the agent as an untrusted client: read-only by default, scoped writes, preview and
> confirmation, idempotency, audit, and no database credentials in the tool process. A reviewer can
> inspect the whole boundary from the browser.

## 2. Scope

### 5A — the shippable increment

- Six read tools: properties, meters, usage, abnormal use, portfolio summary, and meter detail.
- One guarded write flow: `preview_reading` → `record_reading` using a signed confirmation token.
- One report tool: deterministic monthly totals plus coverage, with commentary left to the model.
- API additions for usage, portfolio summary, preview, monthly report and audit.
- A local service write key, so the MCP process is not automatically trusted just because it can
  reach the API.
- An internal MCP server sidecar and a narrow API gateway that acts as a real MCP client.
- An **MCP Explorer** page in the React console: tool catalogue, runner, result viewer, transcript,
  session log and boundary notes.
- Tests, screenshots and a sanitised session transcript.

The public demo exposes the read tools, the monthly report and `preview_reading`. `record_reading`
is visible in the Explorer with a disabled state and an explanation; it is enabled only when writes
are enabled locally. This keeps the public API read-only while still showing the whole tool surface.

### 5B — operational depth, separate decision

- Per-meter rules with effective dates and rule versions.
- Reading status: provisional, approved, estimated.
- Review tasks with assignment and closure.
- Real user identity and authorisation.
- A confirmed-write flow in the Explorer for local/demo environments with writes enabled.

5B is not required to ship 5A, but the report and task stories are weaker without it. Do not claim
"approved data" or "assigned tasks" until 5B exists.

### Non-goals

- A raw, unauthenticated public MCP endpoint. The only public surface is the allowlisted Explorer
  gateway; the MCP server itself stays internal.
- A hosted LLM chat in the public demo. The Explorer is deterministic so reviewers need no model
  key and the demo has no token spend.
- OAuth or multi-tenant authorisation in 5A.
- Changing thresholds through a tool.
- Arbitrary SQL, shell or Azure CLI execution.
- Duplicating the REST API as thirty CRUD tools.
- Letting the model trigger business-critical automation on its own.

## 3. Boundary and architecture

```text
Reviewer browser
        │  HTTPS /api/mcp/*
        ▼
Meter Watch API  ── MCP client (HTTP) ──►  meter-watch-mcp sidecar
        │                                      │
        │  HTTP + service key                  │  HTTP (read endpoints)
        ▼                                      ▼
   Meter Watch API  ◄──────────────────────────┘
        │
        ▼
   PostgreSQL

AI client (OpenCode, Claude Desktop, Inspector)
        │ stdio
        ▼
meter-watch-mcp  ── HTTP + X-Api-Key ──►  Meter Watch API  ──►  PostgreSQL
```

The MCP server runs in two transports from one codebase:

- **stdio** for local AI clients and MCP Inspector.
- **Streamable HTTP** for the API gateway when it runs as an internal Container Apps sidecar.

Rules:

- The MCP server holds an API URL and a write key. It never holds a connection string.
- All validation, anomaly logic, token verification and audit live in the API.
- The MCP server maps Problem Details to structured tool errors; it does not reimplement rules.
- Stdout is reserved for the MCP protocol. Logs go to stderr.
- Read tools are paginated and capped. No tool returns an unbounded table.
- The gateway is a real MCP client. It does not call the API directly or fake a transcript.
- The gateway allowlists tools, validates arguments against the tool schema, rate-limits anonymous
  callers and refuses write tools when `Features:WritesEnabled=false`.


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
| `GET` | `/api/mcp/tools` | Tool catalogue for the Explorer, with schemas and annotations |
| `POST` | `/api/mcp/tools/{name}/invoke` | Allowlisted MCP tool call; returns result, error, latency and transcript |

### MCP Explorer API

`GET /api/mcp/tools` returns the tool catalogue the sidecar advertises, filtered to the tools the
gateway allows in the current environment:

```json
{
  "server": { "name": "meter-watch", "version": "0.1.0", "transport": "streamable-http" },
  "tools": [
    {
      "name": "find_abnormal_use",
      "description": "Find meters above the current threshold.",
      "inputSchema": { "type": "object", "properties": { "propertyId": { "type": "string" } } },
      "annotations": { "readOnlyHint": true, "destructiveHint": false },
      "available": true
    }
  ],
  "writesEnabled": false
}
```

`POST /api/mcp/tools/{name}/invoke` accepts `{ "arguments": { ... } }` and returns:

```json
{
  "tool": "find_abnormal_use",
  "isError": false,
  "durationMs": 42,
  "result": { "content": [ ... ], "structuredContent": { ... } },
  "transcript": {
    "request": { "jsonrpc": "2.0", "method": "tools/call", "params": { "name": "...", "arguments": {} } },
    "response": { "jsonrpc": "2.0", "result": { ... } }
  }
}
```

The gateway never returns the MCP server URL, service key, upstream headers or connection strings.
The transcript is generated from the real MCP client session, not assembled by the UI.

### 5.1 Reviewer experience: MCP Explorer

The Explorer is a first-class page in the console, not a documentation appendix. It is reachable
from the header tab **MCP Explorer** and by deep link at `/#mcp`.

### Layout

1. **Boundary header** — "Live MCP server, read-only demo" and a small diagram:
   browser → API gateway → MCP sidecar → API → PostgreSQL. A badge states that the MCP process has
   no database credentials.
2. **Tool catalogue** — cards for every advertised tool, with a read-only / preview / write badge,
   a one-line description and an expandable input schema. Write tools are visible but marked
   `Disabled in this demo`.
3. **Runner** — tool selector, generated form fields from the input schema, seeded defaults
   (for example `find_abnormal_use` with no filter), a **Run tool** button and a **Reset** button.
4. **Result** — human-readable summary plus a raw JSON tab. Shows latency, `isError`, `truncated`
   and the number of rows returned.
5. **Transcript** — the JSON-RPC `tools/call` request and response, with a copy button. Secrets and
   upstream headers are removed server-side before the response leaves the API.
6. **Session log** — the last ten calls in this browser session: tool, argument summary, status and
   duration. It is client-side; read calls are not persisted.
7. **Safety notes** - what the reviewer can and cannot do: reads, the monthly report and preview
   only in the public demo; writes require `Features:WritesEnabled=true` and a local service key;
   no SQL, shell or Azure CLI tools exist.

### Behaviour

- The catalogue loads from the live MCP server; there is no hard-coded tool list in the browser.
- Running a tool calls the gateway with the selected arguments. The gateway validates the name
  against the allowlist, validates the arguments against the tool schema, and calls the MCP server.
- `preview_reading` is enabled in the demo because it is read-only. It returns the validation
  result, projected change and a confirmation token, but the token cannot be redeemed while writes
  are disabled.
- `record_reading` is rendered disabled with the message "Writes are disabled in the public demo".
  In local mode it becomes a two-step preview → confirm flow.
- Tool errors are shown as structured errors, not stack traces. The UI distinguishes
  `validation_failed`, `writes_disabled`, `unauthorized`, `not_found` and `api_unavailable`.
- The page works at 375px, is keyboard operable, and has no serious or critical axe violations.
- The session log and last result survive a tab switch but not a page reload.

### Why a deterministic client

The Explorer is not an LLM chat. A reviewer does not need a model key, an account or a spend budget
to inspect the boundary. The same MCP server is exercised by OpenCode, Claude Desktop or MCP
Inspector over stdio; the evidence includes one real client transcript as well. This avoids turning
the public demo into an unauthenticated model proxy while still showing the actual protocol.


### Preview and confirmation

Preview is read-only: it validates the reading, checks duplicates and issues a token, but does not
write. It remains available when `Features:WritesEnabled=false`, so the Explorer can show the
guarded flow. Only `record_reading` is blocked in the public demo.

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
  MeterWatch.Mcp/            .NET 8 console app, stdio + Streamable HTTP
    Program.cs
    MeterWatchApiClient.cs
    Tools/PropertyTools.cs
    Tools/MeterTools.cs
    Tools/ReadingTools.cs
    Tools/ReportTools.cs
    Transports/StdioTransport.cs
    Transports/HttpTransport.cs
    Contracts/
  MeterWatch.Mcp.Tests/      Tool contract, error-mapping and transport tests
```

Use the official C# MCP SDK (`ModelContextProtocol`), pinned to an exact version at implementation
time. Add both projects to `MeterWatch.sln`.

### Transport and deployment

- `dotnet run --project mcp/MeterWatch.Mcp` defaults to stdio for local clients.
- `--http` (or `MCP_TRANSPORT=http`) listens on `MCP_HTTP_PORT` (default `8081`) using the SDK's
  Streamable HTTP transport.
- In Azure the MCP server is a **second container in the API Container App**, not a public app.
  The API gateway calls `http://localhost:8081`; the sidecar calls the API on
  `http://localhost:8080`.
- The sidecar has no ingress, no public URL and no database credentials. It receives only
  `METERWATCH_API_URL`, `METERWATCH_ACTOR=mcp-demo` and an optional `METERWATCH_API_KEY`.
- The API image and the MCP image are built and pushed by the same ACR task in the deploy workflow.
- The API container app gains `MCP_SERVER_URL=http://localhost:8081` and `MCP_GATEWAY_ENABLED=true`.
  In local development `MCP_GATEWAY_ENABLED` can point at a separately started MCP process.
- The sidecar scales with the API revision and costs nothing extra beyond the API replica.
- If the sidecar is unhealthy, the Explorer shows `mcp_unavailable`; the rest of the console and
  API continue to work.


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
- The HTTP transport exposes the same tool catalogue as stdio.

### Gateway and MCP Explorer

- The gateway allowlist rejects unknown tools and write tools when writes are disabled.
- Argument validation rejects missing or wrong-typed fields before the MCP call.
- Rate limiting returns `429` with a retry hint after the per-IP budget.
- The transcript contains a real `tools/call` request and response and no upstream URL or key.
- The catalogue renders every allowed tool; disabled write tools are visible and non-runnable.
- Running `find_abnormal_use` returns the seeded anomalies and a latency.
- A validation failure renders a structured error, not a stack trace.
- The session log records the call and survives a tab switch.
- The page passes axe with no serious or critical violations at desktop and 375px.
- The 375px layout has no horizontal overflow and the runner remains usable.

### Evidence

- A sanitised transcript showing:
  1. `find_abnormal_use` against the seeded data,
  2. `check_usage` for one meter,
  3. a rejected duplicate,
  4. a preview and confirmed write,
  5. the audit event.
- Screenshots of the MCP Explorer: tool catalogue, a live result and the transcript at desktop and
  375px.
- A live call from the public demo showing the same result as a local MCP client.
- `dotnet test` output including the API, MCP and gateway tests.
- The exact MCP client configuration used.

## 8. Milestones

| Step | Work | Exit criteria |
|---|---|---|
| 5.0 | This plan and ADR 0003 | Reviewed |
| 5.1 | Usage, portfolio summary, report endpoints + tests | `dotnet test` green |
| 5.2 | Preview token, write key, audit table + tests | Tamper and replay tests green |
| 5.3 | MCP server, stdio + HTTP transports, tool tests | Tools listed by MCP Inspector |
| 5.4 | MCP sidecar, API gateway and allowlist | Live `tools/call` from the gateway |
| 5.5 | MCP Explorer UI, accessibility and UI tests | Reviewer can run a read tool from the console |
| 5.6 | Evidence, README, client config, demo deploy | Screenshots and transcript reproduced from a clean run |
| 5B | Rules, reading status, tasks, identity | Separate decision after 5A |

## 9. Acceptance criteria

- The MCP process has no database credentials.
- `dotnet test` covers the new API, MCP and gateway behaviour.
- A read query returns real seeded data.
- A duplicate reading is rejected with `duplicate_reading`.
- A tampered or expired confirmation token is rejected.
- A confirmed write creates exactly one reading and one audit event.
- With writes disabled, the write tool returns `writes_disabled`.
- A reviewer can navigate to **MCP Explorer** from the console header, see the tool catalogue, run
  `find_abnormal_use` and inspect the JSON-RPC transcript.
- Disabled write tools are visible and explain why they are disabled; no write can be triggered
  from the public Explorer.
- The transcript is produced by the real MCP client session, not by the UI.
- The MCP page passes axe and works at 375px.
- The README explains the boundary and the local setup in under five minutes.
- No secret appears in tool output, logs or the evidence transcript.

## 10. Risks

| Risk | Mitigation |
|---|---|
| MCP SDK churn | Pin the exact package version; keep the server thin |
| Scope creep into rules and tasks | 5A ships on the current global rule; 5B is separate |
| "Security theatre" criticism | Be explicit: service key is not user auth; the raw MCP endpoint is internal |
| "The Explorer is a mock" criticism | The gateway is a real MCP client; the transcript is captured from the session |
| Anonymous abuse of the gateway | Allowlist, schema validation, per-IP rate limit and read-only tools |
| Sidecar failure takes down the console | The Explorer degrades to `mcp_unavailable`; the API and console stay up |
| Report overclaiming | Compute totals server-side; label coverage and status honestly |
| Demo drift | Deterministic seed, reset script, transcript captured from a clean run |
| HMAC key mishandling | User-secrets locally, Key Vault in Azure, never logged |
| Reviewers cannot run it | In-browser Explorer plus one-command local setup and client config example |

## 11. What not to build

- `run_sql`, `run_shell`, `run_az`.
- `set_threshold` or any rule mutation.
- A tool that returns every reading for every meter.
- A raw, unauthenticated public MCP endpoint.
- An LLM chat proxy in the public demo.
- A hard-coded or pre-recorded transcript presented as live.
- Review-task creation that only happens if the model decides to call a tool. Detection and task
  creation belong in the API, idempotently keyed on meter, period and rule version.

## 12. Phase 5B notes

5B is where the product becomes an operations tool rather than a dashboard:

- `meter_rules`: meter, threshold percent, baseline window, effective from, rule version, changed by.
- `meter_readings.status`: provisional, approved, estimated, with approval metadata.
- `review_tasks`: dedupe key `(meter_id, period, rule_version)`, status, assignee, resolution.
- Real identity for actors, so "who approved this reading" and "who created this task" have answers.

Until 5B, the MCP must not expose task assignment, threshold changes or "approved" reports.
