# Investigator evidence

- Date: 2026-12-05
- Status: phase 1 slice 4 — gateway failures, timeout attribution, pricing preflight and the CI
  database job. Contract, case store, gateway client, loop, scoring and a 3-case replay baseline
  exist; persistence and the 30-case set are next.
- Commit: `bdc0a7d` (slice 4)
- Model: `recorded`, no live LLM or gateway call in this slice

## What exists

- `evals/contracts/case.schema.json` and `report.schema.json`; the case core matches the .NET
  harness and `investigator.*` is additive.
- Pydantic case/report/oracle models and `mw-investigator validate`.
- A read-only gateway client: five-tool allowlist, optional Bearer key, `401` fatal, `429` backoff,
  one retry on 5xx/network.
- Budget: steps, tool calls, tokens, wall time and USD, checked before the next call; the clock is
  injectable. A breach returns a scored partial run rather than discarding the transcript.
- `asyncio.timeout` around every model and tool await, using the remaining wall time. A provider
  `TimeoutError` is labelled `model_timeout`/`tool_timeout`, not a budget breach, by checking whether
  the loop's own deadline expired.
- Pricing from `pricing.toml`; the cost cap fires once a model name and token usage are present.
  Replay uses the `recorded` model and a zero-cost replay basis. An unknown model fails before the
  first turn.
- Gateway failures (`GatewayUnavailable`, `RateLimited`, `ServiceKeyRejected`, `ToolNotAllowed`)
  become scored partial runs with their own stop reasons and a `failure` check.
- The service key is redacted from gateway error details; a test asserts it never appears in an
  exception message or detail.
- Scoring ported from `evals/MeterWatch.Evals/Scorer.cs`: number extraction, evidence from tool
  results plus the question, derived percentages, mentions, excludes, abstention, allowlist, tool
  budget, degraded stop reasons.
- Numeric literals match by value, not substring (`5` does not match `15`); derived percentages need
  both operands in the same tool item, not anywhere in the trace.
- Single-agent loop: strict answer envelope, forced abstention when no tool succeeded, request
  capture, one tool call per turn (parallel calls disabled by contract).
- Replay via `ScriptedModelClient` and `ReplayToolInvoker`, keyed by `(turn, callIndex)` and verified
  with request/arguments hashes. A mismatch is `FixtureDrift`. Fixtures can record tool errors.
- `mw-investigator eval --mode replay` writes `report.json` and `report.md`.

## Commands observed

```text
uv run ruff check .                    -> All checks passed
uv run pytest -m "not db"              -> 63 passed, 1 deselected
uv run pytest -m db                    -> 1 passed (local PostgreSQL 16 and the CI service)
uv run mw-investigator eval ...        -> 3/3 cases passed, 3/3 numbers grounded
```

The database test proves:

- the app role can insert a case, a step (including a retry as a second `attempt` row) and an event,
  and can update `cases`;
- `UPDATE case_steps`, `DELETE case_events` and `DELETE cases` fail with `42501`.

The test runs locally and in the CI job against a `postgres:16-alpine` service.

A retried step is a **new row** with `attempt` incremented; step rows are never updated. The unique
key is `(case_id, seq, attempt)`.

## What the baseline proves

- The loop makes the recorded tool call, feeds the result back, takes the answer and scores it.
- The scoring tests catch ungrounded numbers, coincidental percentages, missing facts, wrong
  abstention, write tools and degraded stop reasons.
- Request and arguments hashes are enforced; changing either fails the fixture.
- A deliberately fabricated answer (`999` properties) fails grounding; a tool error forces
  abstention.

## Not verified

- No live model call and no live gateway call; the fixtures are synthetic and labelled `recorded`.
  This is a harness baseline, not model quality.
- No 30-case set and no seed-contract test yet.
- The loop is in memory; steps/events are not yet written to the case store (P1.4b).
- No live oracle client; replay oracle values come from the fixture, so they are self-consistent by
  construction.
- No citations or retrieval; no approval flow; no Azure database.
- Plain non-percent numbers ground against any number anywhere in the tool results; field-aware
  grounding is a later refinement. The percentage rule is already item-scoped.
- No expected-fail fixture in the replay baseline yet; the negative cases are unit tests.
- CI runs the non-database suite, the database grant test against `postgres:16-alpine`, and the
  3-case replay; the `investigator` job passed in 21s.
