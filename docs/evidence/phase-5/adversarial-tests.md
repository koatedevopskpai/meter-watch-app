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
| Valid answer | `Chat_executes_a_read_tool_and_returns_the_answer` | deterministic stub | PASS |
| Malformed provider reply | `Malformed_provider_response_is_a_controlled_chat_failure` | simulated | PASS |
| Malformed tool arguments | `Malformed_tool_arguments_are_a_controlled_chat_failure` | simulated | PASS |
| Tool denial | `Denied_tool_is_reported_as_unavailable_not_as_an_exception` | simulated | PASS |
| Tool failure redaction | `Tool_failure_text_is_redacted_from_the_model` | simulated | PASS |
| Timeout | `Provider_timeout_is_a_controlled_chat_failure` | simulated | PASS |
| Exhausted daily budget | `Exhausted_budget_refuses_before_the_provider_call` | deterministic | PASS |
| Tool-call limit | `Tool_call_limit_returns_an_explicit_stop_message` | simulated | PASS |
| Prompt injection in tool data | `Injected_text_in_tool_data_is_sent_as_data_not_instructions` | simulated | PASS |
| Spoofed forwarding header | `Rate_limit_key_ignores_a_forged_forwarded_for_header` | deterministic | PASS |
| Unknown question / abstention | No formal test; the system prompt asks the model to say it does not know | **GAP** | Not proven |
| Stale source | No source inventory/citations yet | **GAP** | Layer 2 |
| Retry exhaustion | No retry policy yet | **GAP** | Layer 1 |
| Duplicate action | Phase 5B not built | **NOT BUILT** | Layer 5 |
| Approval expiry | Phase 5B not built | **NOT BUILT** | Layer 5 |
| Forgotten memory | No memory layer | **NOT BUILT** | Layer 4 |
| Rollback/recovery | No write path | **NOT BUILT** | Layer 5 |

## What the tests establish

- A malformed provider response, malformed tool arguments and a provider timeout become
  `llm_unavailable` responses, not unhandled 500s.
- Tool exception text is logged server-side and replaced with a generic message before it reaches
  the model.
- A tool outside the fixed allowlist is refused even if the MCP server labels it read-only.
- The rate-limit key ignores a caller-supplied `X-Forwarded-For`.

## What they do not establish

- That a live model resists prompt injection.
- That the model abstains on an unsupported question.
- That a retry policy converges or that a duplicate write is prevented.
- That the daily budget survives a restart or is shared across replicas.
