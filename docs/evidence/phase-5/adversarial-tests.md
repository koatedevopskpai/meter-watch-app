# Adversarial and failure tests

These are deterministic or simulated tests. They are not evidence of live-model quality; no live
provider key was used. The provider and MCP server are stubbed so each case is reproducible.

Commands:

```text
dotnet test api/MeterWatch.Api.Tests/MeterWatch.Api.Tests.csproj
dotnet test mcp/MeterWatch.Mcp.Tests/MeterWatch.Mcp.Tests.csproj
```

## Required cases

| Case | Test | Kind | Result |
|---|---|---|---|
| Valid answer with sources | `Chat_executes_a_read_tool_and_returns_a_grounded_answer` | deterministic stub | PASS |
| Malformed provider reply | `Malformed_provider_response_is_a_controlled_chat_failure` | simulated | PASS |
| Malformed tool arguments | `Malformed_tool_arguments_are_a_controlled_chat_failure` | simulated | PASS |
| Invalid answer JSON | `Invalid_answer_json_becomes_a_controlled_abstention` | simulated | PASS |
| No tool support / abstention | `An_answer_without_a_successful_tool_result_abstains` | simulated | PASS |
| Tool denial | `Denied_tool_is_reported_as_unavailable_not_as_an_exception` | simulated | PASS |
| Tool failure redaction | `Tool_failure_text_is_redacted_from_the_model` | simulated | PASS |
| Timeout | `Provider_timeout_is_a_controlled_chat_failure` | simulated | PASS |
| Retry then success | `Retries_a_transient_provider_failure_once` | simulated | PASS |
| Retry exhaustion | `Retry_exhaustion_is_a_controlled_failure` | simulated | PASS |
| Caller cancellation | `Caller_cancellation_propagates` | deterministic | PASS |
| Exhausted daily budget | `Exhausted_budget_refuses_before_the_provider_call` | deterministic | PASS |
| Shared persistent budget | `The_daily_budget_is_shared_and_fails_closed` | PostgreSQL | PASS |
| Tool-call limit | `Tool_call_limit_returns_an_explicit_abstaining_stop` | simulated | PASS |
| Prompt injection in tool data | `Injected_text_in_tool_data_is_sent_as_data_not_instructions` | simulated | PASS |
| Spoofed forwarding header | `Rate_limit_key_ignores_a_forged_forwarded_for_header` | deterministic | PASS |
| Whole-API rate limit | `The_whole_api_is_rate_limited_after_the_configured_budget` | integration | PASS |
| Tampered confirmation token | `A_tampered_confirmation_token_is_rejected` | deterministic | PASS |
| Expired confirmation token | `An_expired_confirmation_token_is_rejected` | deterministic | PASS |
| Wrong-meter token | `A_token_for_another_meter_is_rejected` | deterministic | PASS |
| Idempotent replay | `A_previewed_reading_is_recorded_once_and_replays_idempotently` | PostgreSQL | PASS |
| Duplicate period | `A_previewed_reading_is_recorded_once_and_replays_idempotently` | PostgreSQL | PASS |
| Write/audit key | `Write_and_audit_endpoints_require_the_service_key_when_configured` | integration | PASS |
| Chat key | `Chat_requires_the_service_key_when_configured` | integration | PASS |
| Per-call audit event | `A_tool_call_writes_one_audit_event_with_a_hash_not_the_raw_arguments` | PostgreSQL | PASS |
| Sidecar audit endpoint | `A_sidecar_tool_call_writes_an_audit_event_with_a_server_assigned_actor` | integration | PASS |
| Direct sidecar tool-call audit | `A_direct_tool_call_posts_a_sidecar_audit_event` | simulated | PASS |
| Audit ignores `X-Actor` | `Write_audit_actor_comes_from_the_client_label_not_the_actor_header` | PostgreSQL | PASS |
| Explorer write gate | `Does_not_list_write_tools_when_the_explorer_gate_is_off` | deterministic | PASS |
| Explorer invoke gate | `Explorer_write_tools_are_denied_when_the_explorer_gate_is_off` | integration | PASS |
| Explorer write key | `Explorer_write_tools_require_the_write_key_when_the_gate_is_on` | integration | PASS |
| Production proxy key guard | `Proxy_injection_is_rejected_without_the_explicit_override` | deterministic | PASS |
| Production writes-without-key guard | `Writes_without_a_key_are_rejected_without_the_explicit_override` | deterministic | PASS |
| Proxy marker rejected when the flag is off | `Proxy_write_header_is_rejected_when_proxy_injection_is_disabled` | integration | PASS |
| Proxy marker accepted when the flag is on | `Proxy_write_header_is_allowed_when_proxy_injection_is_enabled` | integration | PASS |
| Sidecar sends the service key | `Preview_and_record_send_the_service_key_to_the_api` | simulated | PASS |
| Per-client forwarded rate limit | `Forwarded_client_addresses_get_separate_rate_limit_buckets` | integration | PASS |
| Two-proxy forwarded chain | `Two_trusted_proxy_hops_resolve_the_client_address_for_the_rate_limit` | integration | PASS |
| CGNAT proxy hops | `Carrier_grade_nat_proxy_hops_are_trusted` | integration | PASS |
| Write audit event | `A_recorded_reading_writes_one_audit_event` | PostgreSQL | PASS |
| Public demo write denial | `Writes_are_forbidden_when_the_public_demo_switch_is_off` | integration | PASS |
| Public demo audit denial | `Audit_is_not_public_when_writes_are_disabled` | integration | PASS |
| Stale source | No source inventory/version field yet | **GAP** | Layer 2 |
| Duplicate proposal (persisted) | Token idempotency is proven; a persisted proposal table is not built | **PARTIAL** | Layer 5 |
| Approval expiry (persisted) | Token expiry is proven; a persisted approval record is not built | **PARTIAL** | Layer 5 |
| Forgotten memory | No memory layer | **NOT BUILT** | Layer 4 |
| Rollback/recovery | No write rollback UI; the transaction and audit are atomic | **GAP** | Layer 5 |
| Named-user approval | No user identity or RBAC | **GAP** | Layer 5 |
| Live-model injection resistance | Stubbed only | **GAP** | Layer 7 |

## What the tests establish

- A malformed provider response, malformed tool arguments, invalid answer JSON and a provider
  timeout become controlled responses or abstentions, not unhandled 500s.
- Tool exception text is logged server-side and replaced with a generic message before it reaches
  the model.
- Sources come from tool data, not model claims, and an unsupported answer abstains.
- A tool outside the fixed allowlist is refused even if the MCP server labels it read-only.
- The rate-limit key ignores a caller-supplied `X-Forwarded-For`.
- A write requires a valid, unexpired, meter-bound token and (when configured) the write key.
- Replaying a token is idempotent; a different token for the same period is a duplicate.
- A write and its audit row are committed together.
- Explorer and chat tool calls write an audit event with an argument hash, status and latency.
- The daily budget is shared across instances.

## What they do not establish

- That a live model resists prompt injection.
- That the model abstains reliably on every unsupported question; the service enforces abstention
  when there is no successful tool result, but not semantic unsupportedness.
- That a named user approved a write.
- That a trusted edge enforces per-client limits.
- That a retry policy converges under a real provider outage.
- That the daily budget is shared across regions or separate databases.
