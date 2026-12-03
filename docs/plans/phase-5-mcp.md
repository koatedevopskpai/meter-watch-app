# Phase 5 plan: Meter Watch MCP boundary

- Status: 5A and the guarded-write 5B increment are implemented — read tools, MCP Explorer, private chat, per-call audit, grounded answers, service-key controls and the preview -> record flow; the public demo stays read-only
- Evidence: [phase 5](../evidence/phase-5/README.md)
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

The 5A portfolio claim is not "I added MCP". It is:

> I treated the agent as an untrusted client: read-only by default, schema-validated tools, no
> database credentials in the tool process, and an inspectable boundary in the browser.

The 5B target adds scoped writes, preview and confirmation, idempotency and audit.

## 2. Scope

### 5A — the shippable increment

Implemented in the current build:

- Five read tools: `list_properties`, `get_property`, `get_meter_readings`,
  `find_abnormal_use`, `get_portfolio_summary`.
- An internal MCP server sidecar and a narrow API gateway that completes the `initialize`
  lifecycle, derives the allowlist from `readOnlyHint` and caches the catalogue.
- An **MCP Explorer** page in the React console: tool catalogue, runner, result viewer, transcript,
  session log and boundary notes.
- An optional **private chat mode** for the owner's runs: a server-side OpenAI-compatible chat loop
  over the read-only MCP tools. The public demo shows the chat panel disabled and never asks the
  reviewer for a model key.
- API-side filters and limits, reading date ranges, published output schemas, compact tool text and an
  8 KB cap on tool results sent to the chat model.
- Tests, screenshots and a sanitised session transcript.

The public demo exposes the five read tools only. The guarded `preview_reading` -> `record_reading`
flow is implemented for local and private mode behind `METERWATCH_WRITES_ENABLED=true` and
`Features:WritesEnabled=true`; the public demo advertises neither tool. The monthly report,
`list_meters`, `get_meter`, `check_usage`, per-meter rules and review tasks remain future work. The
public demo also keeps `LlmChatEnabled=false`; chat is a private-mode feature.

### 5B — operational depth

Implemented in this increment:

- Guarded `preview_reading` -> `record_reading` flow with an HMAC confirmation token, five-minute
  expiry, exact-value binding, single-use idempotency key and a transactional audit row.
- A confirmed-write flow in the Explorer for local/private environments with writes enabled.
- Write and audit service-key gate, plus private-chat service-key gate.
- Per-call audit for Explorer and chat tool calls.
- Grounded chat answers with sources and an explicit abstention flag.

Still future work:

- `list_meters`, `get_meter` and `check_usage` read tools.
- Monthly report tool.
- Per-meter rules with effective dates and rule versions.
- Reading status: provisional, approved, estimated.
- Review tasks with assignment and closure.
- Real user identity, roles and a persisted approval record.

Do not claim "approved data", "assigned tasks" or "approved by a named user" until those exist.

### Non-goals

- A raw, unauthenticated public MCP endpoint. The only public surface is the allowlisted Explorer
  gateway; the MCP server itself stays internal.
- A public or anonymous LLM chat. Chat requires a server-side OpenAI-compatible key and is enabled
  only for private runs. The reviewer never supplies or needs a model key.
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
- **internal JSON-RPC HTTP** for the API gateway when it runs as a sidecar. This bridge is not a
  public Streamable HTTP endpoint; external clients use stdio.

Rules:

- The MCP server holds an API URL and a write key. It never holds a connection string.
- All validation, anomaly logic, token verification and audit live in the API.
- The MCP server maps Problem Details to structured tool errors; it does not reimplement rules.
- Stdout is reserved for the MCP protocol. Logs go to stderr.
- Read tools are paginated and capped. No tool returns an unbounded table.
- The gateway speaks MCP JSON-RPC over the internal bridge, completes the `initialize` lifecycle
  and caches the catalogue. It does not call the API directly or fake a transcript.
- The gateway allowlists tools, validates arguments against the tool schema, rate-limits anonymous
  callers and refuses write tools when `Features:WritesEnabled=false`.


## 4. Tool surface

Tool names use `properties` to match the API and UI. "Site" remains the human-facing synonym in
prompts and documentation.

### Read tools

Implemented in 5A:

| Tool | Input | Output |
|---|---|---|
| `list_properties` | `query?` | id, name, address, postcode, meter count |
| `get_property` | `propertyId` | property, time zone, meters with latest and previous reading |
| `get_meter_readings` | `meterId`, `take?` (1-50), `from?`, `to?` | readings newest first, count, `truncated` |
| `find_abnormal_use` | `propertyId?`, `utility?` | flagged meters, change %, baseline, reading date |
| `get_portfolio_summary` | none | property, meter and anomaly counts by utility |

The current rule is the existing global 20% over a trailing three-period average. Per-meter rules are
5B. `get_meter_readings` uses `take + 1` internally so `truncated` is accurate.

5B read tools (not implemented):

| Tool | Input | Output |
|---|---|---|
| `list_meters` | `propertyId?`, `utility?` | id, serial, utility, unit, latest reading and date |
| `get_meter` | `meterId` | meter, latest and previous reading, installed date, current rule |
| `check_usage` | `meterId`, `period` (`YYYY-MM`) | current, previous, change %, baseline, threshold, rule version, status |

`check_usage` status values: `within_threshold`, `above_threshold`, `insufficient_history`.
### Write flow (5B — implemented for local/private mode)

| Tool | Input | Output |
|---|---|---|
| `preview_reading` | `meterId`, `readingDate`, `value`, `source?` | resolved meter, duplicate flag, validation errors, previous reading, projected change, `proposalId`, `confirmationToken`, `expiresAt` |
| `record_reading` | `confirmationToken` | created reading, audit id, `idempotentReplay` |

`record_reading` takes **only the token**. The meter, period, value and source are inside the signed
payload, so the model cannot change a value between preview and write. To change anything, call
`preview_reading` again. The token expires after five minutes. The proposal id is the audit
idempotency key; replaying the token returns the original reading instead of creating a duplicate.
The public demo keeps both tools unadvertised because `Features:WritesEnabled=false`.

### Report (5B — not in the current build)

| Tool | Input | Output |
|---|---|---|
| `generate_monthly_report` | `propertyId`, `period`, `format` (`markdown` or `json`) | deterministic totals, coverage, per-meter status, anomalies, commentary sections |

Totals are computed in code. The model may write commentary; it may not invent numbers. In 5B,
reading status is reported as `imported` or `manual`; "approved" and "estimated" arrive with 5B.

### Resources (5B candidate — not implemented)

- `meterwatch://properties`
- `meterwatch://properties/{id}`
- `meterwatch://meters/{id}/readings`
- `meterwatch://portfolio/{period}`
- `meterwatch://reports/{propertyId}/{period}`

### Prompts (5B candidate — not implemented)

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
| `POST` | `/api/meters/{id}/readings` | Commit a previewed reading; token only, plus the write key when configured |
| `GET` | `/api/reports/monthly?propertyId=&period=` | Structured report data (future) |
| `GET` | `/api/audit/events?entityId=` | Capped audit trail; private/operator surface, key-protected when configured |
| `GET` | `/api/mcp/tools` | Tool catalogue for the Explorer, with schemas and annotations |
| `POST` | `/api/mcp/tools/{name}/invoke` | Allowlisted MCP tool call; returns result, error, latency and transcript |
| `POST` | `/api/mcp/chat` | Private-mode chat loop over read-only MCP tools; `404` when disabled, `401` when the chat key is required |

Implemented: the three `/api/mcp/*` routes, the read endpoints, preview, record and audit. The usage,
portfolio summary, monthly report, rules and task routes remain future work.
### MCP Explorer API

`GET /api/mcp/tools` returns the tool catalogue the sidecar advertises, filtered to the tools the
gateway allows in the current environment:

```json
{
  "server": { "name": "meter-watch", "version": "0.1.0", "transport": "internal-json-rpc" },
  "tools": [
    {
      "name": "find_abnormal_use",
      "description": "Find meters above the current threshold.",
      "inputSchema": { "type": "object", "properties": { "propertyId": { "type": "string" } } },
      "annotations": { "readOnlyHint": true, "destructiveHint": false },
      "available": true
    }
  ],
  "writesEnabled": false,
  "chatEnabled": false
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
The transcript is generated from the actual MCP JSON-RPC exchange, not assembled by the UI.

`POST /api/mcp/chat` is available only when `chatEnabled` is true. It accepts a bounded message
list and returns the assistant message plus the tool calls that were executed:

```json
{
  "message": "Riverside Wharf's water meter is 23.1% above its baseline...",
  "toolCalls": [
    { "name": "find_abnormal_use", "arguments": { "utility": "Water" }, "isError": false, "durationMs": 38 }
  ],
  "usage": { "promptTokens": 812, "completionTokens": 104, "model": "gpt-4o-mini" }
}
```

The server enforces the system prompt, the read-only tool allowlist and the caps. The browser never
receives the provider key or the raw provider response.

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

### Why the public Explorer is deterministic

The public Explorer is not an LLM chat. A reviewer does not need a model key, an account or a spend
budget to inspect the boundary. The same MCP server is exercised by OpenCode, Claude Desktop or MCP
Inspector over stdio; the evidence includes one real client transcript as well. This avoids turning
the public demo into an unauthenticated model proxy.

### Private chat mode

The owner can enable a chat tab for private runs. It is off in the public demo and never asks a
reviewer for a key.

- `Features:LlmChatEnabled=true` enables `POST /api/mcp/chat`; otherwise the endpoint returns `404`.
- Configuration is OpenAI-compatible: `Llm:BaseUrl` (for example `https://api.openai.com/v1`),
  `Llm:ApiKey`, `Llm:Model` (default `gpt-4o-mini`). The key lives in user-secrets locally and Key
  Vault in a private deployment. It is never sent to the browser.
- The server calls `chat/completions` with the MCP read tools as function definitions. Tool calls
  are executed through the same gateway/MCP client used by the deterministic runner.
- Only read-only tools are exposed to the model. `preview_reading` is allowed; `record_reading` and
  any future write tool are filtered out even if the model asks for them.
- Caps: six tool calls per turn, 800 output tokens, ten requests per hour per session, and a daily
  request budget that fails closed. A provider error returns a structured `llm_unavailable`.
- The UI shows the assistant answer and the tool-call trace, so a private transcript is still
  inspectable. The public demo renders the same tab disabled with "Private mode: no model key is
  used in this demo."
- The key is never logged; request logs record the model name, token counts and tool names only.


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
  MeterWatch.Mcp/            .NET 8 app, stdio + internal JSON-RPC HTTP
    Program.cs
    McpServer.cs
    McpTools.cs
    MeterWatchApiClient.cs
    StdioServer.cs
    Contracts.cs
  MeterWatch.Mcp.Tests/      Tool contract, error-mapping and transport tests
```

The server implements the MCP JSON-RPC surface (`initialize`, `tools/list`, `tools/call`, `ping`)
directly. The official C# SDK was evaluated first, but its current preview line pulls
Microsoft.Extensions 10/11 packages that are unsupported on net8 and failed at runtime; this
implementation keeps the API and sidecar on the same runtime and the protocol surface small enough
to audit. If the SDK publishes a net8-compatible line, the tool definitions can move without
changing the gateway contract.

### Transport and deployment

- `dotnet run --project mcp/MeterWatch.Mcp -- --stdio` is the MCP client path. It reads
  newline-delimited JSON-RPC on stdin and writes responses to stdout; logs go to stderr.
- Without `--stdio` it runs an ASP.NET Core host and exposes `POST /mcp` plus `/health`. This is an
  internal bridge for the API gateway, not a public Streamable HTTP endpoint.
- In Azure the MCP server is a **second container in the API Container App**, not a public app.
  The API gateway calls `http://localhost:8081/mcp`; the sidecar calls the API on
  `http://localhost:8080`.
- The sidecar has no ingress, no public URL and no database credentials. It receives only
  `METERWATCH_API_URL`, `METERWATCH_ACTOR=mcp-demo` and an optional `METERWATCH_API_KEY`.
- The API image and the MCP image are built and pushed by the same deploy workflow before the full
  apply.
- The API container app uses `Mcp__Enabled=true` and `Mcp__ServerUrl=http://localhost:8081/mcp`.
  In local development the same values point at a separately started MCP process.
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
- With `LlmChatEnabled=false`, the chat tab is disabled and `/api/mcp/chat` returns `404`.
- With a stub provider and `LlmChatEnabled=true`, a chat turn executes a read tool and returns the
  tool-call trace.
- The chat loop never exposes `record_reading`, even when the model requests it.
- The chat tool-call cap and daily budget fail closed.
- No provider key appears in the browser bundle, API response or logs.

### Evidence

Evidence is captured in `docs/evidence/phase-5/`:

- A sanitised transcript showing `find_abnormal_use` against the seeded data, a rejected duplicate,
  a preview and confirmed write, and the audit event (local/private mode).
- Screenshots of the MCP Explorer: tool catalogue, a live result and the transcript at desktop and
  375px.
- A live call from the public demo showing the same result as a local MCP client.
- `dotnet test` output including the API, MCP and gateway tests.
- The exact MCP client configuration used.
- The [guarded write evidence](../evidence/phase-5/guarded-writes.md) and
  [controls evidence](../evidence/phase-5/controls.md).

## 8. Milestones

| Step | Work | Status |
|---|---|---|
| 5.0 | Plan and ADR 0003 | Done |
| 5.1 | Five read tools, MCP server, sidecar and gateway | Done |
| 5.2 | MCP Explorer and private chat | Done |
| 5.3 | P0 protocol hardening | Done |
| 5.4 | P1 initialize lifecycle, readOnly allowlist and catalogue cache | Done |
| 5.5 | Evidence and deploy | Done |
| 5.6 | Per-call audit, grounded answers, retry/timeout, persistent budget, auth and edge limits | Done |
| 5.7 | Guarded preview/record, confirmation token, idempotency and write audit | Done |
| 5B | Report, usage tools, rules, tasks, user identity and persisted approval | Planned |

## 9. Acceptance criteria (5A)

- The MCP process has no database credentials.
- `dotnet test` covers the API, MCP and gateway behaviour.
- A read query returns real seeded data.
- A reviewer can navigate to **MCP Explorer** from the console header, run `find_abnormal_use` and
  inspect the JSON-RPC transcript.
- Invalid tools and arguments return `-32602`; notifications receive no response.
- No write tool is advertised by the MCP server; the Explorer explains that writes are 5B.
- The transcript is produced by the actual MCP JSON-RPC exchange, not by the UI.
- The MCP page passes axe and works at 375px.
- The public demo has `chatEnabled=false`; the chat panel is disabled and no model key is requested.
- In a private run with an OpenAI-compatible key, the chat answers using read-only MCP tools and
  shows the tool-call trace.
- The provider key never appears in the browser bundle, API response, logs or evidence.
- The README explains the boundary and the local setup in under five minutes.
- No secret appears in tool output, logs or the evidence transcript.

### 5B guarded-write acceptance (implemented)

- A duplicate reading is rejected with `duplicate_reading`.
- A tampered token returns `400`; an expired token returns `410`; a wrong-meter token returns `400`.
- A confirmed write creates exactly one reading and one audit event.
- Replaying the same token returns the original reading and audit id, not a duplicate.
- With writes disabled, preview and record return `403` and the MCP server does not advertise them.
- With the write key required, a missing key returns `401`.
- Explorer and chat tool calls write one `mcp.tool.called` audit event each.
- The chat answer includes sources and an abstention flag; invalid answer JSON becomes an abstention.
- The daily budget is shared across instances.
- Monthly report totals, per-meter rules, reading status, review tasks and named-user approval are
  **not** implemented.

## 10. Risks

| Risk | Mitigation |
|---|---|
| MCP protocol drift | Contract tests for initialize/tools/list/tools/call; verify with MCP Inspector |
| Scope creep into rules and tasks | 5A ships on the current global rule; 5B is separate |
| "Security theatre" criticism | Be explicit: service key is not user auth; the raw MCP endpoint is internal |
| "The Explorer is a mock" criticism | The gateway sends real JSON-RPC calls; the transcript is captured from the exchange |
| Anonymous abuse of the gateway | Allowlist, schema validation, per-IP rate limit and read-only tools |
| Model cost or key abuse | Chat is private-only, server-side, capped and budgeted; the public demo never enables it |
| Prompt injection through tool output | Read-only tools, no secrets in tool output, bounded context and output tokens |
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
- A public or anonymous LLM proxy. Chat exists only in private mode with a server-side key.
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
