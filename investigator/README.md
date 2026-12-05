# Meter Watch Investigator

- Status: phase 1 replay baseline and the first live run are complete. Contract, case-store
  migration, read-only gateway client, single-agent loop, replay runner, live model client and REST
  oracle are implemented. Retrieval and the planner are next.
- Parent plan: [docs/plans/investigator.md](../docs/plans/investigator.md)
- Scaffold: [docs/plans/investigator-scaffold.md](../docs/plans/investigator-scaffold.md)

A separate Python service over the existing Meter Watch MCP gateway. It never replaces the current
repo, never calls the MCP sidecar directly, and never gets a write credential in phase 1.

## Boundaries

- Read-only: the client allowlists the five read tools and rejects any other name before a request.
- Transport: `POST /api/mcp/tools/{name}/invoke` on the API gateway, internal ingress.
- Identity: an optional `Authorization: Bearer` service key (32+ characters). `401` is fatal; `429`
  backs off within the case budget.
- No writes, no approvals, no planner, no retrieval in phase 1.

## Commands

```powershell
# Install the project and its dev tools (Python 3.12 via uv)
cd investigator
uv sync

# Contract and client tests; no database or model key
uv run pytest -m "not db"
uv run ruff check .

# Validate case files against the shared JSON Schema
uv run mw-investigator validate cases/*.json

# Replay all cases; controls are labelled, not hidden
uv run mw-investigator eval --mode replay

# Live run: provider key required, never commit it
$env:OPENAI_API_KEY = "<key>"
$env:OPENAI_BASE_URL = "https://api.openai.com/v1"   # optional
$env:OPENAI_MODEL = "gpt-4o-mini"                    # optional
uv run mw-investigator eval --mode live --case latest-e1003 --max-cost-usd 0.05
uv run mw-investigator eval --mode live --out artifacts/investigator/live --max-cost-usd 0.50

# Regenerate the recorded baseline from a running seeded API (development only)
uv run python scripts/seed_snapshot.py
uv run python scripts/build_cases.py
uv run python scripts/fill_fixture_hashes.py --all

# Inspect the gateway catalogue (requires a running API)
$env:METERWATCH_BASE_URL = "http://127.0.0.1:8080"
uv run mw-investigator gateway-tools

# Migration status (after the local database exists)
$env:INVESTIGATOR_DATABASE_URL = "postgresql://investigator_app:localdev@127.0.0.1:5435/investigator"
uv run python -m mw_investigator.db.migrate --status

# Ordered events for a stored case
uv run mw-investigator events --case <uuid>
```

## Live mode

```powershell
$env:OPENAI_API_KEY = "<key>"          # never commit it
$env:OPENAI_BASE_URL = "https://api.openai.com/v1"
$env:OPENAI_MODEL = "gpt-4o-mini"
uv run mw-investigator eval --mode live --out artifacts/investigator/live --max-cost-usd 0.50
```

The runtime oracle reads the API's REST endpoints, independently of the MCP tools. The report and a
per-case transcript are written under `--out`; the report records the model, commit, pricing hash,
per-case cost and total cost, outcomes, false-abstention and false-answer rates. Structured output is
on by default (`OPENAI_STRUCTURED_OUTPUT=true`) and returns `{outcome, answer, reason, subject}`;
ADR 0006 defines the outcome contract. A replay-only control is excluded from an all-case live run,
so the live denominator is 27 should-pass + 8 applicable controls. Live controls are informational:
a control passing does not fail the run. The first committed run (`gpt-4o-mini`, 36 cases) is
[docs/evidence/investigator/live/run-1](../docs/evidence/investigator/live/run-1/README.md), with a
re-score under the new contract in
[rescored/](../docs/evidence/investigator/live/run-1/rescored/rescored.md). The three live
baselines (before 17–20/27, after guard 21–22/27, post-scorer 21–22/27) are in
[baseline](../docs/evidence/investigator/live/baseline/README.md),
[baseline-after](../docs/evidence/investigator/live/baseline-after/README.md) and
[baseline-post-scorer](../docs/evidence/investigator/live/baseline-post-scorer/README.md).

## Local case store

```powershell
# Creates mw-investigator-db on 127.0.0.1:5435, the investigator_app role, and applies the migrations
./scripts/create_local_db.ps1

$env:INVESTIGATOR_TEST_ADMIN_URL = "postgresql://postgres:localdev@127.0.0.1:5435/investigator"
$env:INVESTIGATOR_TEST_APP_URL = "postgresql://investigator_app:localdev@127.0.0.1:5435/investigator"
uv run pytest -m db
```

The migrations are `0001_cases.sql` and `0002_grants.sql`, applied by
`src/mw_investigator/db/migrate.py` with a `schema_migrations` table (version, name, checksum).
A changed file that was already applied is rejected. The role gets `UPDATE` on `cases`, `INSERT` on
steps/events, and no `UPDATE`/`DELETE` on the append-only tables.

## Layers

This service follows the Meter Watch layer gates: 1 (strict answers, budgets, timeouts), 2
(deterministic grounding, ported from `evals/MeterWatch.Evals/Scorer.cs`), 3 (allowlist, typed tools,
audit), 5 (approval, later), 7 (evals) and 8 (service credential). Memory and documents are out of
phase 1.
