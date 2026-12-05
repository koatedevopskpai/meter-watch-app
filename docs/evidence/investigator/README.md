# Investigator evidence

- Date: 2026-12-05
- Status: phase 1 replay baseline complete — 30 cases, a committed seed snapshot, the case-store
  writes and a versioned migration runner. Live model/oracle clients are next.
- Commit: pending merge (update after the PR)
- Model: `recorded`, no live LLM or gateway call in this slice

## What exists

- `evals/contracts/case.schema.json` and `report.schema.json`; the case core matches the .NET
  harness and `investigator.*` is additive. `investigator.expectedFailure` marks a case that is
  meant to fail.
- 30 cases and 30 fixtures across the coverage matrix:
  - 5 single-tool, 5 anomaly, 5 multi-hop, 4 missing-data, 4 wrong-site, 3 injection, 2 write
    refusal, 2 ambiguity.
  - 3 of them are expected failures: a fabricated number, a wrong-site answer, and a tool error.
- `fixtures/seed.json` is a snapshot of the seeded portfolio (3 properties, 7 meters, 2 anomalies).
  `scripts/seed_snapshot.py` regenerates it; `scripts/build_cases.py` regenerates the cases and
  fixtures; `scripts/fill_fixture_hashes.py --all` records the request/argument hashes.
- `tests/test_seed_contract.py` checks that every case's oracle references a seeded serial/property,
  every fixture oracle matches the seed, and the snapshot is internally consistent.
- Pydantic case/report/oracle models and `mw-investigator validate`.
- A read-only gateway client: five-tool allowlist, optional Bearer key, `401` fatal, `429` backoff,
  one retry on 5xx/network, and service-key redaction.
- Budget: steps, tool calls, tokens, wall time and USD, checked before the next call; partial runs
  are kept. Pricing is validated before the first turn.
- `asyncio.timeout` around every model and tool await, with provider timeouts distinguished from the
  loop's wall-clock deadline.
- Failure handling: gateway errors, `model_error` and `tool_error` become scored partial runs;
  `FixtureDrift` is re-raised so replay drift is never masked as a tool failure.
- Scoring ported from `evals/MeterWatch.Evals/Scorer.cs`: number boundaries, item-scoped derived
  percentages, mentions, excludes, abstention, allowlist, tool budget and degraded stop reasons.
- Single-agent loop with a recorder; `PostgresCaseRepository` writes `case.started`, insert-only
  step rows plus `step.completed` events in one transaction, and `case.finished`.
- Migration runner with `schema_migrations` (version/name/checksum), transactional apply and drift
  detection; CI and the local script use it.
- `mw-investigator events --case <uuid>` prints the ordered event log.

## Commands observed

```text
uv run ruff check .                    -> All checks passed
uv run pytest -m "not db"              -> 97 passed, 4 deselected
uv run pytest -m db                    -> 4 passed (local PostgreSQL 16 and the CI service)
uv run mw-investigator eval ...        -> 30/30 cases as expected (27 passed, 3 expected failures)
```

The replay report also shows **14/17 grounded numbers**: the 14 numbers in the passing cases are all
grounded; the three ungrounded numbers are the deliberate expected failures. The report labels them
`EXPECTED FAIL` and would label an expected-fail case that starts passing `UNEXPECTED PASS`.

The database tests prove migration idempotence and checksum drift, the role boundary, and the
case-store projection rebuilt from events.

## What the baseline proves

- All 27 intended-to-pass cases pass their checks; the 3 expected failures fail for the intended
  reasons (fabricated number, wrong site, tool error).
- The seed contract prevents a case from silently referencing a meter or property that no longer
  exists, and prevents a fixture oracle from drifting from the seeded values.
- Request and argument hashes are enforced; changing either fails the fixture.
- A budget breach, gateway failure, model exception or tool exception keeps the partial transcript
  and is scored.

## Not verified

- No live model call and no live gateway call; every fixture is synthetic and labelled `recorded`.
  This is a harness baseline, not model quality.
- No live oracle client; fixture oracle values are checked against the committed seed snapshot, not
  against a running API.
- Plain non-percent numbers ground against any number anywhere in the tool results; field-aware
  grounding is a later refinement.
- No retrieval, planning, approvals, multi-agent or memory; those are phases 2–5.
- The seed snapshot is generated from a running API and committed; the contract test uses the
  snapshot, not a live seed check.
- CI runs the non-database suite, the database tests against `postgres:16-alpine`, and the 30-case
  replay.
