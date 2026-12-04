# Guarded write evidence

- Scope: local/private mode only; the public demo keeps `Features:WritesEnabled=false`
- Date: 2026-12-03
- ADR: [0004](../../adr/0004-guarded-writes-audit-and-grounding.md)

## What is implemented

- `preview_reading` validates a meter, date, value, source and duplicate period. It returns the
  previous reading, baseline average, projected change, proposal id, a short-lived confirmation token
  and an expiry. It does not write a reading.
- `record_reading` takes only the token. The meter, date, value and source are inside the HMAC-signed
  payload. The API verifies the signature, expiry and meter before writing.
- The token expires after five minutes. The proposal id is the audit idempotency key. A replay
  returns the original reading and audit id; a concurrent replay is resolved by the unique index.
- The reading and one `reading.created` audit event are saved in one transaction.
- The write and audit endpoints require `X-Api-Key` when `Features:RequireWriteKey=true`.
- The MCP server advertises `preview_reading` and `record_reading` only when
  `METERWATCH_WRITES_ENABLED=true`; the gateway also requires `Features:WritesEnabled=true`.
- The Explorer has a one-click "Use token in record_reading" handoff.

## Local test evidence

```text
dotnet test MeterWatch.sln --configuration Release
```

Observed on 2026-12-03:

```text
Passed!  - Failed: 0, Passed: 74, Skipped: 0, Total: 74 - MeterWatch.Api.Tests
Passed!  - Failed: 0, Passed: 22, Skipped: 0, Total: 22 - MeterWatch.Mcp.Tests
```

The API tests cover:

| Case | Test |
|---|---|
| Preview -> record -> idempotent replay -> duplicate | `A_previewed_reading_is_recorded_once_and_replays_idempotently` |
| Invalid value/date rejected before a token | `Invalid_readings_are_rejected_by_preview_before_a_token_is_issued` |
| Public demo returns 403 | `Writes_are_forbidden_when_the_public_demo_switch_is_off` |
| Tampered token returns 400 | `A_tampered_confirmation_token_is_rejected` |
| Expired token returns 410 | `An_expired_confirmation_token_is_rejected` |
| Write/audit service key | `Write_and_audit_endpoints_require_the_service_key_when_configured` |
| One `reading.created` audit event | `A_recorded_reading_writes_one_audit_event` |
| Audit is private when writes are off | `Audit_is_not_public_when_writes_are_disabled` |
| Token round trip, wrong meter, tamper, expiry | `ConfirmationTokenServiceTests` |
| Shared daily budget | `The_daily_budget_is_shared_and_fails_closed` |

The MCP tests cover:

| Case | Test |
|---|---|
| Write tools hidden when disabled | `Write_tools_are_not_advertised_when_writes_are_disabled` |
| Annotations when enabled | `Write_tools_are_advertised_when_writes_are_enabled` |
| Preview -> record sends only the token | `Preview_then_record_sends_only_the_token_to_the_api` |
| Record requires a token | `Record_reading_requires_a_token` |
| API error becomes a structured tool error | `An_api_error_maps_to_structured_tool_error` |

## Public demo evidence

After deploy, the verifier checks:

- `writesEnabled=false`
- the MCP catalogue has five read tools
- `chatEnabled=false`
- a direct write returns `403`
- `/api/audit/events` returns `404` because writes are disabled

## What this does not establish

- Named-user approval or role-based authorisation.
- A persisted proposal table with an assignee and an approval screen.
- A live-model write attempt; chat never exposes `record_reading`.
- Protection against a malicious operator who holds both the signing key and the write key.
