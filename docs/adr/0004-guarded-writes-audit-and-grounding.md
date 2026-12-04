# ADR 0004: Guarded writes, audit and grounded chat

- Status: Accepted, implemented for phase 5B
- Date: 2026-12-03
- Supersedes: the 5B boundary notes in ADR 0003

## Context

Phase 5A proved a read-only MCP boundary and a private chat loop. The remaining risks were not about
adding more tools:

- A write tool could change a value between preview and commit.
- A retried or replayed request could create a duplicate reading.
- A tool call left no durable record of who called what, with which arguments, or how long it took.
- The chat answer was free text. It could not say which records supported it, and it had no explicit
  abstention state.
- The daily budget was a process counter, and the chat endpoint had no service authentication.
- The public demo had no edge rate limit, no operational alerts and no runbook.

The public demo must stay read-only. The guarded write path is for local and private runs.

## Decision

### Write flow

1. `preview_reading` validates the meter, date, value, source and duplicate period. It computes the
   previous reading and projected change. It does not write a reading.
2. Preview returns a `proposalId`, a short-lived `confirmationToken` and an `expiresAt`. The token
   is HMAC-SHA256 over a canonical payload containing the meter, date, value, source, issue time,
   expiry and proposal id. It is base64url encoded.
3. `record_reading` takes **only** the token. The meter, date, value and source are inside the signed
   payload. To change anything, the caller must preview again.
4. The API verifies the signature, expiry and meter, then writes the reading and one
   `reading.created` audit event in the same transaction.
5. `audit_events.idempotency_key` is the proposal id. A replay returns the original reading and audit
   id instead of creating a duplicate. A concurrent replay is resolved by the unique index.
6. Write and audit endpoints require `X-Api-Key` when `Features:RequireWriteKey=true`. This is a
   service boundary, not user authentication.

The public demo keeps `Features:WritesEnabled=false`, so preview and record return `403` and the MCP
server does not advertise either tool. Local/private mode sets `METERWATCH_WRITES_ENABLED=true` on
the MCP sidecar and a confirmation signing key on the API.

### Audit

`audit_events` is append-only:

```text
id, occurred_at, actor, action, entity_type, entity_id,
before jsonb, after jsonb, idempotency_key, source, correlation_id, details jsonb
```

Every Explorer and chat tool call writes `mcp.tool.called` with the tool name, SHA-256 argument hash,
status, latency, error code, source and correlation id. The raw arguments are not stored in the
audit row. A confirmed write writes `reading.created` with the before/after state and the approval
metadata.

### Grounded chat

- The system prompt treats tool output as data, never instructions.
- The model must return a JSON object: `answer`, `abstain`, `reason`.
- The service validates the JSON locally. A malformed answer is retried once and then becomes a
  controlled abstention (`stopReason=invalid_response`), not a 500.
- Sources are derived deterministically from the successful tool results, not from model claims. A
  successful tool with no identifiable record contributes a tool-level source.
- If no successful tool result supports the answer, the service forces `abstain=true`.
- The response includes `message`, `abstain`, `sources`, `stopReason`, `toolCalls` and usage.

### Controls

- Explicit request timeout and caller cancellation.
- Up to two provider attempts for transient HTTP failures, with an explicit
  `failed after N attempts` stop.
- Database-backed daily budget using an atomic PostgreSQL upsert.
- Service key for private chat when configured.
- Coarse global rate limit for `/api`, plus the stricter MCP policy.
- 5xx and latency metric alerts, and a short incident runbook.
- CI actions pinned to commit SHAs; Trivy image scans at `CRITICAL,HIGH` severity.

### Security review follow-up

- The browser Explorer has a second write gate, `Features:ExplorerWritesEnabled` (default false).
  Write tools are not listed or invoked through the Explorer unless both the write path and this
  gate are on. A private API/MCP client can still write with the service key. Do not enable this
  gate on a publicly reachable web tier; the proxy-injected key is an operator convenience, not
  user authentication.
- `Features:ProxyWriteKeyEnabled` records that the local proxy injects the write key. The API
  refuses to start with it set unless `Features:AllowUnsafeLocalOverrides` is true, so a public deployment cannot silently
  hand the key to every visitor. Nginx marks proxied writes with `X-Proxy-Write-Key`; the API rejects
  the marker when the flag is off. The Development appsettings file is excluded from the container
  image; Compose sets the override explicitly, so the environment name alone cannot disable the
  guards.
- Without the explicit override the API refuses to start with `WritesEnabled=true` and
  `RequireWriteKey=false`. The demo Terraform validates `writes_enabled=false`, so the public
  deployment cannot accidentally enable writes.
- The audit actor is server-assigned. Caller `X-Actor` and `X-Correlation-Id` are ignored;
  `X-Client` is a channel label set by the sidecar or overwritten by nginx. The web proxy strips
  any key from `/api/audit/`, so the audit surface is not proxied with the write key.
- `ForwardedHeaders` has `ForwardLimit=null` and trusts the configured private proxy networks,
  including the Azure CGNAT range (`100.64.0.0/10`), private IPv6 and IPv4-mapped private ranges, so
  the rate limit is per client rather than one shared ingress/nginx bucket. The limiter is in-memory
  per replica; a distributed limiter is future work.
- The API, MCP and web images run as non-root. The web image uses
  `nginxinc/nginx-unprivileged` on port 8080.
- CI adds Playwright e2e, CodeQL, Gitleaks, a NuGet vulnerability audit, a non-root image check and
  HIGH/CRITICAL Trivy scans.

## Consequences

Positive:

- A model cannot alter the value it previewed.
- A replay is idempotent, and every write has a durable audit row.
- The answer contract is inspectable: sources and abstention are part of the response.
- The budget survives restarts and is shared across replicas.
- The public demo remains read-only and the private surfaces are key-gated.

Negative:

- The service key is shared-secret authentication, not user identity or role-based authorisation.
- The rate limit is keyed on the immediate peer. Behind the web proxy it is a shared bucket.
- The confirmation token is stateless; the audit row is the durable approval record. A dedicated
  proposal/approval table with assignees is a later increment.
- The chat answer contract depends on the model following a JSON instruction; invalid output is
  handled as an abstention rather than a hard failure.

## Rejected alternatives

- **Raw date/value write endpoint.** It cannot bind the model's preview to the committed values.
- **Model-supplied sources.** The model can invent them; sources must come from tool data.
- **In-memory budget.** It resets on restart and is not shared across replicas.
- **Exposing `record_reading` in the public demo.** The public surface has no user auth and no
  operational reason to accept writes.
- **A full approval UI with assignees in this phase.** It needs user identity, which the demo does
  not have. The token + service key + audit row is the smallest defensible gate.

## Evidence

- [Guarded write evidence](../evidence/phase-5/guarded-writes.md)
- [Controls and grounding evidence](../evidence/phase-5/controls.md)
- [Adversarial test map](../evidence/phase-5/adversarial-tests.md)
