# Investigator evidence

- Date: 2026-12-05
- Status: phase 1 slice 5 — case-store writes, a versioned migration runner, generic failure
  handling and the `events` command. The loop persists steps and events; the 30-case set and the
  live clients are next.
- Commit: pending merge (update after the PR)
- Model: `recorded`, no live LLM or gateway call in this slice

## What exists

- `evals/contracts/case.schema.json` and `report.schema.json`; the case core matches the .NET
  harness and `investigator.*` is additive.
- Pydantic case/report/oracle models and `mw-investigator validate`.
- A read-only gateway client: five-tool allowlist, optional Bearer key, `401` fatal, `429` backoff,
  one retry on 5xx/network, and redaction of the service key from error details.
- Budget: steps, tool calls, tokens, wall time and USD, checked before the next call; a breach keeps
  the partial run. Pricing is validated before the first turn.
- `asyncio.timeout` around every model and tool await. A provider `TimeoutError` is labelled
  `model_timeout`/`tool_timeout`; our deadline is `budget: wall_time`.
- Failure handling: gateway errors, `model_error` and `tool_error` become scored partial runs with a
  `failure` check. `FixtureDrift` is re-raised so replay drift is never masked as a tool failure.
- Scoring ported from `evals/MeterWatch.Evals/Scorer.cs`: number boundaries, item-scoped derived
  percentages, mentions, excludes, abstention, allowlist, tool budget and degraded stop reasons.
- Single-agent loop: strict answer envelope, forced abstention when no tool succeeded, request
  capture, one tool call per turn (parallel calls disabled by contract).
- Case store: `PostgresCaseRepository` creates the case, writes `case.started`, one insert-only
  `case_steps` row plus a `step.completed` event per completed turn in one transaction, and updates
  the case status/version with `case.finished`.
- Migration runner: `schema_migrations` with version/name/checksum, transactional apply and drift
  detection. CI and the local script both use it; no SQL splitting on `;`.
- `mw-investigator events --case <uuid>` prints the ordered event log.
- Replay via `ScriptedModelClient` and `ReplayToolInvoker`, keyed by `(turn, callIndex)` and verified
  with request/arguments hashes.

## Commands observed

```text
uv run ruff check .                    -> All checks passed
uv run pytest -m "not db"              -> 66 passed, 4 deselected
uv run pytest -m db                    -> 4 passed (local PostgreSQL 16 and the CI service)
uv run mw-investigator eval ...        -> 3/3 cases passed, 3/3 numbers grounded
```

The database tests prove:

- migrations apply once, are tracked with checksums, and a changed applied file is rejected;
- the app role can insert a case, a step (including a retry as a second `attempt`) and an event,
  and can update `cases`, while `UPDATE case_steps`/`DELETE` on the append-only tables fail with
  `42501`;
- a real loop run writes `case.started`, three `step.completed` rows/events and `case.finished`; the
  step projection rebuilt from the events matches the `case_steps` rows, and the case ends
  `completed` with `version = 1`.

## What the baseline proves

- The loop makes the recorded tool call, feeds the result back, takes the answer and scores it.
- The scoring tests catch ungrounded numbers, coincidental percentages, missing facts, wrong
  abstention, write tools and degraded stop reasons.
- Request and arguments hashes are enforced; changing either fails the fixture.
- A deliberately fabricated answer (`999` properties) fails grounding; a tool error forces
  abstention; a budget breach and a model/tool exception keep the partial transcript.

## Not verified

- No live model call and no live gateway call; the fixtures are synthetic and labelled `recorded`.
  This is a harness baseline, not model quality.
- No 30-case set and no seed-contract test yet.
- No live oracle client; replay oracle values come from the fixture, so they are self-consistent by
  construction.
- Plain non-percent numbers ground against any number anywhere in the tool results; field-aware
  grounding is a later refinement.
- No expected-fail fixture in the replay baseline yet; the negative cases are unit tests.
- No citations or retrieval; no approval flow; no Azure database.
- CI runs the non-database suite, the database tests against `postgres:16-alpine`, and the 3-case
  replay.
