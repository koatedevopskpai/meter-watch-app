# Chat review follow-up

- Date: 2026-12-04
- Scope: the private chat loop, message handling, tool arguments and budget status
- Deployed commit: `6cc4541` — https://github.com/koatedevopskpai/meter-watch-app/actions/runs/47360594292

## Findings and fixes

| # | Finding | Fix | Test |
|---|---|---|---|
| 1 | Chat could offer and execute write tools when writes were enabled | The chat tool list is filtered to the five read tools, and every tool call is checked against `McpGateway.IsReadTool` before execution. `preview_reading` is excluded too, because it belongs to the write flow. | `Chat_never_offers_write_tools_even_when_they_are_enabled`, `Chat_never_executes_a_write_tool_even_when_writes_are_enabled` |
| 2 | The newest chat message was dropped after eight messages | `ChatRequestReader` keeps the last eight messages; the endpoint no longer keeps the oldest eight. | `Keeps_the_newest_eight_messages`, `Non_string_content_and_roles_are_handled_safely` |
| 3 | Unparseable tool arguments could leave a default `JsonElement` in the trace | `JsonException` is classified as `invalid_arguments`; the trace uses an empty object, so response serialization cannot fail. | `Unparseable_tool_arguments_are_invalid_arguments_not_a_broken_trace` |
| 4 | Exhausted daily budget returned 502 like a provider outage | The budget throws `ChatBudgetExhaustedException`; the endpoint returns `429` with `Retry-After: 60`. | `An_exhausted_chat_budget_returns_429`, `The_daily_budget_is_shared_and_fails_closed` |
| 5a | Truncating at 2000 chars could split a surrogate pair | `TextTruncation.Truncate` backs off a high surrogate; the same helper caps tool output. | `Truncation_does_not_split_a_surrogate_pair`, `A_complete_pair_is_kept` |
| 5b | Budget is global, not per caller | Documented limitation. Chat is key-gated; per-caller quotas would need caller identity. | n/a |
| 5c | One request can make several provider calls | Documented. The request budget is a request cap, not a hard token/cost cap. | n/a |
| 5d | API key is sent to the configured base URL | Configuration boundary. The base URL is operator-controlled; the key is never logged. | n/a |
| 5e | Chat body was parsed before the message cap was applied | Kestrel caps request bodies at 64 KB. | configuration; no unit test |

## Grounding limitation

Grounding is structural, not numeric:

- An answer is accepted as grounded when at least one tool call succeeded.
- The service does not verify that numbers in the answer match the tool output.
- `sources` lists every entity from every successful tool result, not only the entities the answer
  cites.

The no-tool-result case does abstain. Numeric claim verification and claim-level citations remain
future work.

## What remains solid

- Client-supplied assistant messages are wrapped and marked untrusted; other roles are forced to
  user.
- Tool output is capped at 8 KB and tool errors are redacted.
- Tool calls, request time and output tokens are capped.
- Model output is strict JSON; a non-abstaining answer with no successful tool result abstains.
- Every tool call is audited; audit failure does not break the turn.
- The budget is an atomic database upsert.
- React escapes model text.

## Local results

```text
105 API tests passed
23 MCP tests passed
24 web tests passed
```
