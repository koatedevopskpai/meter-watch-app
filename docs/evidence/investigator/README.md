# Investigator evidence

- Date: 2026-12-05
- Status: phase 1 slice 2 — single-agent loop, scoring port and a 3-case replay baseline.
- Commit: `f66364a` (slice 2)
- Model: `recorded`, no live LLM or gateway call in this slice

## What exists

- `evals/contracts/case.schema.json` and `report.schema.json`; the case core matches the .NET
  harness and `investigator.*` is additive.
- Pydantic case/report/oracle models and `mw-investigator validate`.
- A read-only gateway client: five-tool allowlist, optional Bearer key, `401` fatal, `429` backoff,
  one retry on 5xx/network.
- Budget module: steps, tool calls, tokens, wall time and USD, each checked before the next call.
  The clock is injectable for tests.
- Scoring ported from `evals/MeterWatch.Evals/Scorer.cs`: number extraction (dates, list markers and
  identifier digits excluded), evidence from tool results plus the question, derived percentages,
  mentions, excludes, abstention, allowlist, tool budget, stop reason.
- Single-agent loop: strict final-answer JSON, forced abstention when no tool succeeded, model/tool
  steps, request capture for replay, and typed budget failures.
- Replay via `ScriptedModelClient` and `ReplayToolInvoker`, keyed by `(turn, callIndex)` and verified
  with request/arguments hashes. A mismatch is `FixtureDrift`.
- `mw-investigator eval --mode replay` writes `report.json` and `report.md`.

## Commands observed

```text
uv run ruff check .                    -> All checks passed
uv run pytest -m "not db"              -> 47 passed, 1 deselected
uv run pytest -m db                    -> 1 passed (local PostgreSQL 16 at 127.0.0.1:5435)
uv run mw-investigator eval ...        -> 3/3 cases passed, 3/3 numbers grounded
```

Replay baseline:

```text
[PASS] anomaly-water
[PASS] portfolio-count
[PASS] unknown-meter
3/3 cases passed.
```

The database test still proves the app role can insert and update `cases`, and gets `42501` on
`UPDATE case_steps`, `DELETE case_events` and `DELETE cases`.

## What the baseline proves

- The loop makes the recorded tool call, feeds the result back, takes the answer and scores it.
- The scoring rules catch ungrounded numbers, missing facts, wrong abstention, write tools and
  degraded stop reasons; the negative tests are in `tests/test_scoring.py`.
- Request and arguments hashes are enforced; changing either fails the fixture.

## Not verified

- No live model call and no live gateway call; the fixtures are synthetic and labelled `recorded`.
  This is a harness baseline, not model quality.
- No 30-case set and no seed-contract test yet.
- The loop is in memory; steps/events are not yet written to the case store (P1.4b).
- No citations or retrieval; no approval flow; no Azure database.
- CI runs the non-database suite and the 3-case replay; the `investigator` job passed in 11s. The DB test is local evidence.
