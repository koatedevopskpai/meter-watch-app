# Meter Watch Investigator

- Status: phase 1 scaffold. Contract, case-store migration and the read-only gateway client.
  The single-agent loop, replay runner and eval are next.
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

# Replay the 30 cases; expected failures are labelled, not counted as unexpected
uv run mw-investigator eval --mode replay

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
