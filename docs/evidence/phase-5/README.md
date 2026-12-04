# Phase 5 evidence: MCP Explorer

- Status: live in the rebuilt demo; P0–P2, Phase A/B and Phase C/D/E hardening deployed
- Window: 2026-12-02T20:23:23Z to 2026-12-04T20:23:00Z (teardown pinned; unchanged by the redeploys)
- Public URL: https://ca-mw-demo-za1v6b-web.wonderfulbeach-ca8d8773.uksouth.azurecontainerapps.io
  (intentionally offline after the teardown; the screenshots and JSON below are the durable evidence)
- Deployed commit: `2587f51` (gateway service identity; signed preview echo in `6cc4541`; anomaly threshold and card rule in `9dde139`; browser security headers in `bd13b53`; runtime database role in `2afe662`; reading precision in `5e99e48`; config guards in `e3f7613`; chat hardening in `bd0d41a`; explicit local override in `d7a3b9f`; proxy-marker guard in `0b68cc1`; CGNAT forwarded-chain fix in `94c0307`; previous security deployment `41ced80`)
- Deploy run: https://github.com/koatedevopskpai/meter-watch-app/actions/runs/47391229836
- ACR: `acrmeterwatchza1v6b`
- Images: `meterwatch-web`, `meterwatch-api`, `meterwatch-mcp` at the commit SHA

## Verifier

[smoke-20261204-190103.md](smoke-20261204-190103.md) — **26/26 checks pass**, including:

| Check | Result |
|---|---|
| MCP catalogue available | PASS — 5 tools |
| MCP chat disabled in public demo | PASS — `chatEnabled=false` |
| MCP write tools hidden | PASS — no `preview_reading` or `record_reading` |
| Audit endpoint private in public demo | PASS — HTTP 404 |
| MCP read tool returns anomalies | PASS — 2 anomalies |
| MCP transcript hides upstream endpoints | PASS — no internal host or port |
| MCP sidecar present | PASS — `api` and `mcp` containers |
| Security headers present | PASS — CSP, `nosniff`, `DENY`, `no-referrer`, HSTS |
| Server version hidden | PASS — `server=nginx` |
| Anomaly threshold published | PASS — `anomalyThresholdPercent=20` |

Live boundary checks on the deployed build:

| Check | Result |
|---|---|
| `/api/config` writes | `writesEnabled=false` |
| `/api/mcp/tools` | 5 read tools, `protocolVersion=2025-06-18` |
| `/api/mcp/chat` | disabled |
| `/api/audit/events` | HTTP 404 |
| `/api/meters/{id}/readings/preview` | HTTP 403 |
| `/api/meters/{id}/readings` | HTTP 403 |
| Teardown schedule | `2026-12-04T20:23:00+00:00` |
| Metric alerts | `api-5xx`, `api-latency`; action group `ag-mw-demo-za1v6b` |

Earlier verifier runs at 01:03 UTC and 09:27 UTC recorded a single transient HTTP 0 on
`/health/live`. In both cases the immediate retry and the recorded run returned 200 and completed
26/26. The single failure is a client-side connection reset during a cold start, not a live failure.
The verifier does not currently retry the liveness request; the retry is manual.

The sidecar has no ingress and no public URL. The only public MCP surface is the allowlisted
`/api/mcp/*` gateway.

## P0 protocol hardening

Deployed in `15eea68`. Verified live:

| Check | Result |
|---|---|
| Invalid utility (`Steam`) | HTTP 400, `mcp_protocol_error`, code `-32602` |
| Invalid UUID | HTTP 400, `mcp_protocol_error`, code `-32602` |
| Unknown tool through the gateway | HTTP 403, `tool_not_allowed` |
| `get_meter_readings` with `take=5` | count=5, `truncated=true` |
| Valid `find_abnormal_use` | 2 anomalies, `isError=false` |

Unit coverage added: 12 MCP server tests and 28 API tests. They cover notifications receiving no
response, protocol-version negotiation, unknown tools and invalid arguments returning `-32602`,
tool execution failures returning `isError`, schema validation (UUID, enum, additional properties,
integer bounds), accurate truncation, and safe upstream error messages.

## P1 client credibility

Deployed in `da41247`:

- The gateway sends `initialize` and `notifications/initialized`, and reports the negotiated
  protocol version in `/api/mcp/tools`.
- The allowlist is derived from `annotations.readOnlyHint`; a tool without that hint is not callable.
- The catalogue is cached for 60 seconds and the session handshake is cached for ten minutes.
- The plan and ADR now describe the five implemented read tools; report, preview/record, audit,
  rules and tasks are labelled 5B.

Live checks: `protocolVersion=2025-06-18`, invalid arguments return HTTP 400 with `-32602`, and a
valid `find_abnormal_use` returns two anomalies.

## P2 tool quality

Deployed in `440220d`:

- Properties accept `query` and `limit`; anomalies accept `propertyId`, `utility` and `limit`;
  readings accept `from` and `to`. The MCP tools push these filters to the API instead of filtering
  in memory.
- Every tool publishes an `outputSchema`; the gateway returns it in the catalogue.
- Tool `content` is a short summary; the full data stays in `structuredContent`.
- The chat loop sends `structuredContent`, capped at 8 KB, instead of the full result envelope.
- The anomaly threshold is configured (`Anomaly:ThresholdPercent`, default 20) and the MCP sidecar
  receives the same value for its tool description.
- Tests: 31 API and 15 MCP server tests.

Live checks: `properties?query=Elm` returns 1, `?limit=2` returns 2, `anomalies?utility=Water`
returns 1, a same-day readings range returns 1, and the catalogue exposes `outputSchema`.

## Phase A/B hardening

Deployed in `9bc478f`:

- Malformed provider responses and tool arguments become controlled `llm_unavailable` failures, as
  do provider timeouts; they cannot surface as unhandled 500s.
- Tool exception text is logged server-side and replaced with a generic message before it reaches
  the model.
- The MCP allowlist is the fixed five-tool list intersected with `readOnlyHint`; a mislabelled tool
  cannot become callable.
- The MCP rate limit is keyed on the immediate peer and ignores caller-supplied `X-Forwarded-For`;
  behind the web proxy this is a global bucket, not per-client.
- Explicit timeouts: 15 seconds for the MCP gateway, 60 seconds for the model client.
- The chat budget is an injectable per-instance service, and the system prompt states that tool
  output is data, never instructions.
- Tests: 41 API and 15 MCP server tests. The deterministic/simulated failure map is in
  [adversarial-tests.md](adversarial-tests.md).

Known gaps at that point were response schema and retry policy, citations/abstention, per-call
audit, auth and edge rate limiting, and client-supplied assistant turns while chat is private. The
next section records the work that closed most of them.

## Phase C/D/E: audit, grounding, controls and guarded writes

Deployed in `2afe662` (the C/D/E code first shipped in `5abcaad`; click-to-run in `1d81b4c`; the prominent result layout in `aecbbff`; the security-review fixes in `41ced80`; the CGNAT forwarded-chain fix in `94c0307`; the proxy-marker guard in `0b68cc1`; the explicit local override in `d7a3b9f`; the chat review fixes in `bd0d41a`; the config guards and body cap in `e3f7613`; the reading precision fix in `5e99e48`; the runtime database role in `2afe662`):

- **Audit:** one `mcp.tool.called` event per Explorer/chat call with actor, tool, SHA-256 argument
  hash, status, latency, source and correlation id; one `reading.created` event per confirmed write,
  committed in the same transaction. `/api/audit/events` is private and key-protected when configured.
- **Grounding:** the chat answer is a validated JSON contract with `message`, `abstain`, `sources`,
  `stopReason`, tool trace and usage. Sources are extracted from tool data; an answer with no
  successful tool result abstains; invalid answer JSON becomes a controlled abstention.
- **Controls:** request timeout, cancellation, transient-provider retry with explicit exhaustion,
  database-backed daily budget, chat/write service keys, whole-API rate limit, 5xx/latency alerts,
  runbook, SHA-pinned CI actions and Trivy image scans.
- **Guarded writes:** `preview_reading` -> `record_reading` with a five-minute HMAC token, exact-value
  binding, proposal-id idempotency key, write-key gate and transactional audit. The public demo keeps
  writes and chat off and advertises the five read tools only.
- **Explorer UX:** clicking a read tool runs it with seeded arguments, shows a plain-language result
  summary and scrolls to the result; the result card sits directly under the runner in the main
  column, and write-flow tools still require explicit arguments.
- **Security review:** the write gate, server-assigned audit actor, per-client forwarded rate limit,
  non-root images, evidence redaction and CI hardening are recorded in
  [security-review.md](security-review.md); the live forwarded-chain probe is in
  [rate-limit-live.md](rate-limit-live.md).
- **Chat review:** the chat loop now offers and executes only the five read tools, keeps the newest
  eight messages, classifies unparseable tool arguments, returns `429` for an exhausted budget and
  truncates without splitting surrogate pairs; see [chat-review.md](chat-review.md).
- **Data review:** previews now reject values that cannot be stored exactly in `numeric(18,3)`; the
  API uses a least-privilege runtime role and `audit_events` is INSERT/SELECT-only for that role.
  See [ADR 0005](../../adr/0005-database-runtime-role.md) and
  [data-review.md](data-review.md).
- **Browser headers:** nginx sends a same-origin CSP, `nosniff`, `DENY` framing, `no-referrer`, a
  permissions policy and HSTS with `always`, and hides its version. See
  [security-review.md](security-review.md).
- **Gateway identity:** an optional `Authorization: Bearer` service key identifies the Investigator on
  `invoke` (actor/source `investigator`) with its own `api:`/`mcp:` rate-limit partitions. The key is
  unset in the demo, so the public Explorer path is unchanged. See
  [security-review.md](security-review.md).
- **Web review:** no script-injection sinks, no bundle secrets and a preview -> confirm write flow;
  the nginx header finding is fixed, and the fixed threshold copy, the card/anomaly rule mismatch,
  the confirm-screen values and the small UX items are recorded in [web-review.md](web-review.md).
- **Tests:** 105 API, 23 MCP server, 24 web tests. The failure map is in
  [adversarial-tests.md](adversarial-tests.md), with details in
  [guarded-writes.md](guarded-writes.md) and [controls.md](controls.md).
- **Live:** verifier **26/26**; browser suite **28 passed, 4 skipped**; clicking a read tool in the
  MCP Explorer auto-runs it with seeded arguments and scrolls to a visible result; the public demo
  exposes five read tools, writes and chat off, audit 404, preview/record 403; teardown unchanged.
- **Rate limit:** live probe on one replica returned 300 x 200 + 1 x 429 for one client, while a
  second source got 200. The limiter is per replica; a distributed limiter is future work.
- **Local guarded write:** preview -> record -> idempotent replay, one `reading.created` audit row,
  sidecar `mcp.tool.called` rows and a separate Explorer gateway audit row; see
  [guarded-write-local.md](guarded-write-local.md).

Known limits remain: no named-user approval/RBAC, no persisted proposal/assignee record, the edge
limit is a shared bucket behind the proxy, and there is no live-model quality evaluation.

## Transport evidence

[stdio-session.md](stdio-session.md) is a raw stdio session against the live API: `initialize`, `tools/list` and a `tools/call find_abnormal_use`. The notification produced no response. This exercises the same transport used by Claude Desktop, OpenCode and MCP Inspector.

## Browser checks

`npm run test:demo` against the live URL:

```text
28 passed, 4 skipped
```

The four skipped checks are the write-form accessibility/responsive checks, which skip when
`/api/config` reports writes disabled.

| Check | Result |
|---|---|
| MCP Explorer desktop renders and runs a tool | PASS |
| Clicking a read tool auto-runs it and shows a visible result | PASS |
| JSON-RPC transcript is visible | PASS |
| Private-chat boundary is explained | PASS |
| 375px without horizontal overflow | PASS |
| axe serious/critical violations | PASS |

Screenshots: [desktop](mcp-desktop-1440.png), [375px](mcp-mobile-375.png).
A live `find_abnormal_use` call and its transcript are in [mcp-live-call.json](mcp-live-call.json).

## Private chat

The public demo sets `LlmChat__Enabled=false`; the Explorer shows the chat panel disabled and never
asks for a key. The private path was validated locally against an OpenAI-compatible stub:

```json
{
  "message": "Northgate Court meter E-1001 is 30.9% above its baseline; Riverside Wharf meter W-3002 is 23.1% above.",
  "toolCalls": [
    { "name": "find_abnormal_use", "isError": false, "durationMs": 21 }
  ],
  "usage": { "promptTokens": 145, "completionTokens": 37, "model": "gpt-4o-mini" }
}
```

Local/private configuration:

```powershell
$env:OPENAI_API_KEY = "<key>"
$env:LLMCHAT_ENABLED = "true"
$env:OPENAI_BASE_URL = "https://api.openai.com/v1"   # optional compatible endpoint
$env:OPENAI_MODEL = "gpt-4o-mini"                    # optional
docker compose up -d --build api
```

The provider key stays in the API process; the browser never receives it. The chat loop only exposes
the read-only tools, caps tool calls at six, output at 800 tokens and requests at 50/day.

## Writes

The first MCP build is read-only. The public Explorer explains that phase 5B adds the guarded
`preview_reading` -> `record_reading` flow with a signed confirmation token and audit events. No
write tool is advertised by the MCP server, so there is nothing to disable at the protocol level.

## Teardown

The rebuild re-armed the same Terraform-managed one-time schedule:

- Automation account: `aa-mw-demo-za1v6b` in `rg-meter-watch-tfstate`
- Schedule `teardown-once`, next run **2026-12-04T20:23:00Z**
- Identity: `Contributor` on `rg-meter-watch-demo` only
- The scheduled path was validated end-to-end in phase 4 against a throwaway group

## Implementation notes

- The MCP server is a small .NET 8 JSON-RPC implementation (`initialize`, `tools/list`, `tools/call`,
  `ping`) over stdio and an internal HTTP bridge. The official C# SDK preview pulled
  Microsoft.Extensions 10/11 packages that are unsupported on net8 and failed at runtime; the small
  implementation keeps the API and sidecar on the same runtime.
- The browser gateway sends real MCP JSON-RPC `tools/call` requests, records the request and
  response, and returns the transcript. The UI does not fabricate results. The gateway completes the `initialize`
  lifecycle and caches the catalogue.
- The sidecar runs as the second container in the API Container App and costs nothing extra beyond
  the API replica.
