# Investigator evidence

- Date: 2026-12-05
- Status: phase 1 slice 1 — contract, case-store migration and the read-only gateway client. No
  loop, replay, scoring or live model call yet.
- Commit: `11f2555` (slice 1)
- Model: n/a, no LLM call in this slice

## What exists

- `evals/contracts/case.schema.json` and `report.schema.json`; the case core matches the .NET harness
  and `investigator.*` is additive.
- Pydantic models for the case and report contracts, with aliases and cross-field checks.
- `mw-investigator validate`, which validates files against the schema **and** the model.
- A read-only gateway client: five-tool allowlist, optional Bearer service key, `401` fatal, `429`
  backoff, one retry on 5xx/network, typed errors.
- `0001_cases.sql` (cases, insert-only steps, append-only events, version, waiting states) and
  `0001_grants.sql` (case UPDATE only; steps/events no UPDATE/DELETE; sequence usage).
- A local Postgres 16 bootstrap script and a least-privilege test.

## Commands observed

```text
uv sync --frozen --python 3.12          -> Python 3.12.15, 28 packages
uv run ruff check .                    -> All checks passed
uv run pytest -m "not db"              -> 22 passed, 1 deselected
uv run pytest -m db                    -> 1 passed (local PostgreSQL 16 at 127.0.0.1:5435)
uv run mw-investigator validate ...    -> ok for 3 sample cases
```

The database test proves:

- the app role can insert a case, a step and an event, and can update `cases`;
- `UPDATE case_steps`, `DELETE case_events` and `DELETE cases` fail with `42501`.

## Not verified

- No live gateway call: the API stack was not started for this slice.
- No loop, replay runner, scoring, budget module, 30-case set or baseline report.
- CI runs the non-database suite only; the `investigator` job passed in 14s. The `db` test is local evidence until the DB service is added.
- No Azure/Terraform Investigator database; that is a phase 4 prerequisite if live deployment happens.
