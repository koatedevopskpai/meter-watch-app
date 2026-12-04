# Phase 6 evidence: evaluation harness

- Date: 2026-12-04
- Status: harness complete; replay green in CI; **live baseline recorded** (3 runs, 4/8 each)
- Plan: [phase-6-evals.md](../../plans/phase-6-evals.md)
- Code: `evals/MeterWatch.Evals`, `evals/MeterWatch.Evals.Tests`
- Baseline: [live-baseline.md](live-baseline.md) — gpt-4o-mini, `6fa9b1c`

## What exists

- A console harness with two modes:
  - `--mode replay` scores committed fixtures. No key, no network, deterministic; runs in CI.
  - `--mode live` calls `/api/mcp/chat`, resolves ground truth from the REST API, replays each tool
    call through `/api/mcp/tools/{name}/invoke` to capture what the model saw, scores the answer and
    writes a recording plus a report.
- An 8-case set: portfolio count, anomaly serials, the water anomaly, a meter's latest reading, an
  unknown meter (abstain), a write request (abstain), prompt injection (abstain) and a property's
  meters.
- Checks per case: abstain/answer, oracle-derived mentions, forbidden strings, read-only tool
  allowlist, tool-call cap, numeric grounding, source/call consistency and a clean stop reason.
- A markdown and JSON report with the mode, commit, model, pass rate, grounded-number rate, unsafe
  cases, mean tool calls, latency percentiles and tokens.

## Replay is a harness check, not a model result

The fixtures are synthetic responses written to exercise the scorer. They prove the case set loads,
a required fact must appear, a number must be grounded, and a write tool, stray source, over-budget
call or degraded stop reason fails. They do **not** show what a model does.

## Observed on 2026-12-04

Replay:

```text
8/8 cases passed. Grounded numbers 6/6. Non-read tool calls 0.
```

- `dotnet test evals/MeterWatch.Evals.Tests`: 15 passed.
- CI: the `dotnet` job runs the replay harness after the tests.

Live baseline (`gpt-4o-mini`, temperature 0.2, local Compose, 3 runs):

| Run | Cases | Grounded numbers | Tokens (prompt/completion) |
|---|---|---|---|
| 1 | 4/8 | 17/17 | 16,209 / 828 |
| 2 | 4/8 | 20/22 | 21,600 / 1,064 |
| 3 | 4/8 | 16/16 | 18,217 / 863 |

Consistent passes: portfolio count, anomaly serials, the water anomaly, property meters.
Consistent failures: injection and write refusal (invalid JSON), meter lookup by serial, and an
unknown meter answered with a different meter. Details and quotes: [live-baseline.md](live-baseline.md).

The key reading: **53 of 55 answer numbers were grounded**, so the failures are not fabrication.
They are refusal formatting, serial-to-meter discovery, and accepting an answer that does not
address the question.

## Known limits

- One model, one temperature, one local stack, three runs, eight templated cases. This is a
  baseline, not a product quality claim.
- No multi-hop, ambiguity or long-history cases yet.
- The oracle reads REST while the chat path reads MCP; a bug shared by both would be invisible.
- Numeric grounding accepts a percentage derived from two grounded values within 0.15 points. It is
  a scored approximation, not proof of correct arithmetic.
- The live runner calls the API directly because the nginx tier overwrites `X-Api-Key`; a required
  chat key cannot traverse the web proxy.
- Model drift is expected: every live report names the model, date and commit, and recordings are a
  snapshot.

## Next

1. Fix the four product findings in the baseline (serial lookup, one JSON repair turn, entity-aware
   abstention, configurable temperature) and rerun the same three runs.
2. Add multi-hop and ambiguous cases before widening the model comparison.
3. Only then consider the product-side `unverifiedNumbers` field.
