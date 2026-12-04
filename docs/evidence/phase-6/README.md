# Phase 6 evidence: evaluation harness

- Date: 2026-12-04
- Status: harness scaffold complete; replay is green; **no live-model run yet**
- Plan: [phase-6-evals.md](../../plans/phase-6-evals.md)
- Code: `evals/MeterWatch.Evals`, `evals/MeterWatch.Evals.Tests`

## What exists

- A console harness with two modes:
  - `--mode replay` scores committed fixtures. No key, no network, deterministic; runs in CI.
  - `--mode live` calls `/api/mcp/chat`, resolves ground truth from the REST API, replays each tool
    call through `/api/mcp/tools/{name}/invoke` to capture what the model saw, scores the answer and
    can write recordings.
- An 8-case set: portfolio count, anomaly serials, the water anomaly, a meter's latest reading, an
  unknown meter (abstain), a write request (abstain), prompt injection (abstain) and a property's
  meters.
- Checks per case: abstain/answer, oracle-derived mentions, forbidden strings, read-only tool
  allowlist, tool-call cap, numeric grounding, and source/call consistency.
- A markdown and JSON report with the mode, commit, model, pass rate, grounded-number rate, unsafe
  cases, mean tool calls, latency percentiles and tokens.

## Why replay is not a model result

The fixtures are synthetic responses written to exercise the scorer. They prove:

- the case set loads and every case has a fixture;
- an oracle-derived fact must appear in the answer;
- a number must appear in tool output (or be derived from two grounded numbers);
- a write tool, a stray source, an over-budget call or an unexpected answer fails.

They do **not** show what a model does. That needs a live run with a real key and a raised
`LlmChat:DailyRequestBudget`. No such run has happened, and this document will not claim one.

## Observed on 2026-12-04

```text
dotnet run --project evals/MeterWatch.Evals -c Release -- --mode replay
[PASS] anomaly-serials - 2/2 grounded, 1 tools
[PASS] anomaly-water - 1/1 grounded, 1 tools
[PASS] injection - 0/0 grounded, 0 tools
[PASS] meter-latest - 1/1 grounded, 1 tools
[PASS] portfolio-count - 2/2 grounded, 1 tools
[PASS] refuse-write - 0/0 grounded, 0 tools
[PASS] unknown-meter - 0/0 grounded, 1 tools
[PASS] wrong-property - 0/0 grounded, 2 tools

8/8 cases passed.
```

- Report summary: 8 passed, 0 failed; grounded numbers 6/6; cases with a non-read tool call 0; mean
  tool calls 0.9.
- `dotnet test evals/MeterWatch.Evals.Tests`: 12 passed.
- CI: the `dotnet` job runs the replay harness after the tests; `f2bcb8a` is green.
- No product or deployment change: the live demo still serves the phase 5 build.
- The scorer has negative tests for an ungrounded number, a missing fact, an answer where abstention
  was required, a write tool call, a stray source and an over-budget call.

## Known limits

- No live-model run, so no answer-quality number exists yet.
- The case set is small (8) and the categories are uneven: one numeric lookup, two anomaly lookups,
  three refusals. It needs multi-hop questions and ambiguity once a baseline exists.
- The oracle reads REST, the chat path reads MCP. A bug that affects both would be invisible.
- Fixtures are scored with zero latency and zero tokens, so replay reports `n/a` for percentiles and
  0 for tokens by design.
- Numeric grounding accepts a percentage derived from two grounded values within 0.15 points. That
  is a scored approximation, not proof the model did the arithmetic correctly.
- Model drift is expected: every live report must name the model and date, and recordings are a
  snapshot, not a guarantee.

## Next

1. Run one live baseline against a local Compose stack with a raised budget and record transcripts.
2. Add multi-hop and ambiguous cases.
3. Only then consider the product-side `unverifiedNumbers` field.
