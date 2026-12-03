# Applying the layered AI agent template to Meter Watch

- Shared source: the local-only `agentic-engineering-standards` repository, `v1.0.0` (not published)
- Date: 2026-12-03
- Status: phase 5A is read-only; phase 5B covers writes and human approval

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
| 1 | Private, read-only chat loop with tool-call, token and daily-request caps; malformed output and timeouts become `llm_unavailable` |
| 2 | Answers come from MCP tool data; citations and formal abstention are still thin |
| 3 | Five read-only MCP tools with input/output schemas, allowlist, timeouts and redacted errors |
| 4 | Not implemented |
| 5 | Not implemented; phase 5B |
| 6 | Not implemented |
| 7 | 41 API, 15 MCP server, 6 web tests; adversarial map; 21/21 live verifier; 22 live browser checks; raw stdio session |
| 8 | Public read-only demo; private chat is server-side only; auth and edge rate limiting are future work |

Evidence lives in [docs/evidence/phase-5](../evidence/phase-5/README.md), including the
[MCP Explorer screenshots](../evidence/phase-5/mcp-desktop-1440.png), the
[live tool call](../evidence/phase-5/mcp-live-call.json) and the
[raw stdio session](../evidence/phase-5/stdio-session.md) and the [adversarial test map](../evidence/phase-5/adversarial-tests.md). The repository also has PR CI for the
.NET, web and Terraform checks.

## Remaining gaps against the standard

- **Layer 1:** the chat loop still needs a strict response contract, retry policy and
  cancellation/stop states. Malformed provider output and timeouts are now controlled failures.
- **Layer 2:** the assistant should cite the tool records it used and abstain when no tool result
  supports the answer.
- **Layer 3:** each MCP tool call should emit an audit event with actor, tool, argument hash, result
  status and latency.
- **Layer 5:** writes are correctly deferred. Do not expose `record_reading` until the proposal,
  separate approval, expiry, idempotency and audit flow exists.
- **Layer 8:** no authentication or edge rate limiting; keep the public surface read-only and chat
  private until those controls exist. The MCP limit is keyed on the immediate peer, so behind the
  proxy it is a global bucket, not per-client. The chat endpoint still accepts client-supplied
  assistant turns; that is low risk only while chat is private.

The operating rule is the standard's core rule: model output is untrusted text, not authority. The
application authorises the exact action at the action boundary.
