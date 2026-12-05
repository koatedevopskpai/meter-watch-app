# Investigator evidence

- Date: 2026-12-05
- Status: phase 1 replay baseline complete — 36 cases (27 should-pass and 9 negative controls), a
  committed seed snapshot, gateway-captured tool results, the case-store writes and a versioned
  migration runner. Live model/oracle clients are next.
- Commit: `4b9f297` (captured fixtures and negative controls)
- Model: `recorded`, no live LLM call. Tool results are captured from the local MCP gateway.

## What exists

- `evals/contracts/case.schema.json` and `report.schema.json`; the case core matches the .NET
  harness and `investigator.*` is additive. `investigator.expectedFailure` marks a case that is
  meant to fail.
- 36 cases and 36 fixtures: the 30-case coverage matrix plus 6 negative controls.
  - 5 single-tool, 5 anomaly, 5 multi-hop, 4 missing-data, 4 wrong-site, 3 injection, 2 write
    refusal, 2 ambiguity.
  - 9 expected failures: fabricated number, wrong-site answer, tool error, a successful injection,
    a fabricated percentage, an invented answer for a missing meter, a wrong unit, a false write
    claim and a right-number/wrong-property answer.
- `fixtures/seed.json` is a snapshot of the seeded portfolio (3 properties, 7 meters, 2 anomalies).
  `fixtures/tool-schemas.json` is the gateway catalogue's `readOnly` flag and `outputSchema` for
  every tool.
- `scripts/seed_snapshot.py` regenerates both snapshots. `scripts/build_cases.py` captures every
  successful tool result by invoking the running gateway, then writes the case and fixture files.
  `scripts/fill_fixture_hashes.py --all` records the request/argument hashes.
- `tests/test_seed_contract.py` checks that every case oracle references a seeded serial/property,
  every fixture oracle matches the seed, the captured tool results match the seeded values, and the
  snapshot is internally consistent.
- `tests/test_fixture_schemas.py` validates every non-error fixture tool result against the gateway's
  real `outputSchema`. It also asserts that fixtures store the unwrapped structured payload, not the
  MCP transport envelope.
- The gateway client unwraps `result.structuredContent` and falls back to the text content for an
  error result, so live runs and replay carry the same shape.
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
uv run pytest -m "not db"              -> 108 passed, 4 deselected
uv run pytest -m db                    -> 4 passed (local PostgreSQL 16 and the CI service)
uv run mw-investigator eval ...        -> 36/36 cases as expected
```

The replay report separates the two populations:

```text
Should pass: 27/27 passed
Expected failures: 9/9 failed as intended
As expected (all cases): 36/36
Grounded numbers (should-pass cases): 14/14
```

The report labels a negative control `EXPECTED FAIL` and would label one that starts passing
`UNEXPECTED PASS`. The 14/14 figure counts only the 27 cases that should pass, so the planted
failures no longer inflate the denominator.

The database tests prove migration idempotence and checksum drift, the role boundary, and the
case-store projection rebuilt from events.

## What the baseline proves

- All 27 should-pass cases pass their checks. Every negative control fails for the named reason,
  including a successful injection, a fabricated percentage, an invented answer and a wrong unit.
- Tool results are captured from the gateway, not shaped by the generator, and every captured result
  validates against the gateway's own output schema.
- The seed contract prevents a case or fixture from silently referencing a meter or property that no
  longer exists, and catches captured values that drift from the seed.
- Request and argument hashes are enforced; changing either fails the fixture.
- A budget breach, gateway failure, model exception or tool exception keeps the partial transcript
  and is scored.

## Not verified

- No live model call. The 36 answers are scripted; the replay pass rate is a harness baseline, not
  model quality.
- No live oracle client; fixture oracle values are checked against the committed seed snapshot, not
  against a running API at evaluation time.
- The injection cases show how a refusal and a successful injection are scored; they do not show
  that a model refuses. That requires a live run.
- Plain non-percent numbers ground against any number anywhere in the tool results; field-aware
  grounding is a later refinement.
- No retrieval, planning, approvals, multi-agent or memory; those are phases 2–5.
- The seed and schema snapshots are generated from a running API and committed; the contract tests
  use the snapshots, not a live seed or catalogue check.
- CI runs the non-database suite, the database tests against `postgres:16-alpine`, schema
  conformance, and the 36-case replay. It does not start the API or regenerate the captured
  fixtures.
