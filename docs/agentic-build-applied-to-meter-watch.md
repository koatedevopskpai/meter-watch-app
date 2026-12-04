# Applying the layered AI agent template to Meter Watch

- Shared source: the local-only `agentic-engineering-standards` repository, `v1.0.0` (not published)
- Date: 2026-12-03
- Status: phase 5A read tools and phase 5B guarded writes are implemented; the public demo stays read-only

This section was moved out of the shared template so the standard stays project-neutral.

## Layer roadmap for Meter Watch

1. Keep the current local, synthetic meter log as the deterministic Layer 0 baseline.
2. Add a read-only assistant that explains recorded consumption from approved synthetic site/meter records.
3. Add proposed anomaly follow-up actions, never automatic messages or work orders.
4. Require a property manager to approve an exact proposal before any write or notification.
5. If documents or meter photos are added, preserve field locations and send uncertain readings to review.
6. Add scoped, consented preferences only when they improve the manager's experience.
7. Add evaluations for missing readings, implausible readings, wrong-site access, stale evidence, duplicate proposals, refusal, and rollback.

## Current evidence

| Layer | State |
|---|---|
| 0 | Deterministic domain, EF Core schema, seeded data and API |
| 1 | Strict JSON answer contract, explicit stop reasons, request timeout, caller cancellation, transient-provider retry, read-only tool list, newest-eight message window, invalid-argument handling, tool/token caps and a database-backed daily budget that returns `429` when exhausted |
| 2 | Answers carry deterministically extracted sources and an abstention flag; the system prompt treats tool output as data, never instructions. Grounding is structural (any successful tool result), not numeric claim verification |
| 3 | Five read-only MCP tools plus guarded `preview_reading` / `record_reading` in private mode; input/output schemas, fixed allowlist, timeouts, redacted errors and a per-call audit event |
| 4 | Not implemented; no memory layer |
| 5 | Guarded write: short-lived HMAC confirmation token, exact-value binding, proposal-id idempotency key, service-key gate, one transactional audit row; no user identity or assignee approval UI |
| 6 | Not implemented; no document or photo intake |
| 7 | 105 API, 23 MCP server, 24 web and 15 eval tests; adversarial map; 26/26 live verifier; 32 live browser checks; raw stdio session; 8-case eval harness (replay in CI; 3-run gpt-4o-mini baseline at 4/8) |
| 8 | Service key for writes/private chat, explicit local-override guard, proxy-write marker, forwarded per-client API rate limit, 5xx/latency alerts, runbook, SHA-pinned CI actions and Trivy image scans; the limiter is per replica and there is no user auth |

Evidence lives in [docs/evidence/phase-5](../evidence/phase-5/README.md), including the
[MCP Explorer screenshots](../evidence/phase-5/mcp-desktop-1440.png), the
[live tool call](../evidence/phase-5/mcp-live-call.json), the
[raw stdio session](../evidence/phase-5/stdio-session.md), the
[adversarial test map](../evidence/phase-5/adversarial-tests.md), the
[guarded write evidence](../evidence/phase-5/guarded-writes.md), the
[controls evidence](../evidence/phase-5/controls.md) and the
[chat review evidence](../evidence/phase-5/chat-review.md). The eval harness and its current results
are in [phase 6 evidence](../evidence/phase-6/README.md). The repository also has PR CI for the
.NET, web, Terraform, e2e, CodeQL, secret-scan and container-scan checks.

## Remaining gaps against the standard

- **Layer 2:** grounding is structural: the answer is accepted when any tool call succeeds, numbers
  are not verified against tool output, and `sources` lists every entity from successful results
  rather than claim-level citations.
- **Layer 3:** the fixed allowlist is intersected with the server's annotations, but the MCP server
  and gateway are separate processes and must stay in sync. A contract test covers the catalogue.
- **Layer 4:** no memory or user preferences. This is deliberate; there is no consented data to
  remember.
- **Layer 5:** the confirmation token is the approval artifact. There is no authenticated property
  manager, no assignee, and no persisted proposal table. Do not claim "approved by a named user"
  until that identity layer exists.
- **Data boundary:** the API uses a `meterwatch_app` runtime role; only the bootstrap job uses the
  admin login. The runtime has audit `INSERT`/`SELECT` only, with an explicit UPDATE/DELETE revoke.
  Audit retention and the seeder race are documented in the data review.
- **Layer 6:** no documents, photos or field-location preservation.
- **Layer 7:** the eval harness is in place: an 8-case set, a REST-derived oracle, numeric-grounding
  scoring, fixture replay in CI and a 3-run live baseline (4/8 each, 53/55 numbers grounded). The
  baseline exposed refusal, serial-lookup and entity-abstention failures; there is still no real-user
  trial and no multi-hop or ambiguity case set. See
  [phase 6 evidence](../evidence/phase-6/README.md).
- **Layer 8:** the service key is shared-secret authentication, not user auth. The rate limit is
  keyed on the immediate peer, so behind the web proxy it is a shared bucket. A trusted edge should
  replace it before public chat or writes.

The operating rule is the standard's core rule: model output is untrusted text, not authority. The
application authorises the exact action at the action boundary.
