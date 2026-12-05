# Investigator scaffold

- Status: phase 1 replay baseline, the accepted outcome contract and the first clean three-run live
  baseline are complete. Contract, case store, gateway client, single-agent loop, scoring, 36 cases,
  the seed/schema contract, the replay report, the live model client, the REST oracle, structured
  output, field-aware utility checks, the replay-only control filter and the outcome contract are
  implemented. Retrieval and the planner are next.
- Parent plan: [investigator.md](investigator.md)
- Prerequisite: [gateway service key](investigator-prerequisite-gateway-service-key.md)
- Surface: CLI + library in phase 1. The HTTP API and web UI arrive with approvals in phase 4.

## 0. Progress

- [x] P0.3 case/report JSON Schemas
- [x] P1.1 Python scaffold and CLI
- [x] P1.2 migration, grants and local bootstrap
- [x] P1.3 gateway client
- [x] P1.4a single-agent loop, budget, timeouts, gateway failures and pricing
- [x] P1.4b case-store step/event writes and the projection rebuild
- [x] P1.5 scoring port
- [x] P1.6 30-case matrix (3 controls) + 6 additional controls + the seed/schema contract
- [x] P1.7 36-case replay baseline with gateway-captured tool results
- [x] P1.8 live model client and runtime REST oracle
- [x] P1.9 5-case live pilot and 36-case live run
- [x] P1.10 structured output, field-aware utility checks and replay-only control filter
- [x] P1.11 outcome envelope, absence evidence, report rates and run-1 re-score
- [x] P1.12 first clean three-run live baseline at temperature 0
- [x] P1.13 duplicate-call guard, budget nudge and visible skipped checks
- [x] P1.14 before/after three-run baseline for the guard/nudge
- [x] P1.15 number-word and non-reading utility scorer fixes; post-scorer baseline

## 1. Decisions

| Decision | Choice |
|---|---|
| Layout | `investigator/` in this repo |
| Phase 1 surface | CLI (`run`, `eval`, `events`), no API |
| Database | Separate `investigator` DB + role on the same server; no meter tables |
| Python | `uv`, `ruff`, `pytest`, `pydantic`, `httpx`, `asyncpg`; no ORM |
| Model protocol | OpenAI-compatible; adapter only if a provider feature is needed |
| Transport | API MCP gateway over internal ingress, Bearer service key |
| Case schema | Compatible core with the .NET harness; Investigator extensions separate |
| Events | `case_events` authoritative; `case_steps` a projection |
| Cost | `pricing.toml`, fail on unknown model, hash in the report |
| Demo | Replay-only public site; live runs local/CI |

## 2. Tree

```text
investigator/
  README.md
  pyproject.toml
  .env.example
  Dockerfile
  pricing.toml
  src/mw_investigator/
    __init__.py
    cli.py                 # run | eval | events
    config.py              # settings, budgets, gateway URL, model
    contracts/
      case.py              # case file, compatible core + extensions
      evidence.py          # EvidenceItem, Citation, Proposal
      report.py            # report fields shared by both harnesses
    gateway/
      client.py            # REST: tools, invoke; 401 fatal, 429 backoff
      models.py            # catalogue/result models
    db/
      migrations/0001_cases.sql
      repository.py        # one transaction for step + events
      state.py             # transitions, optimistic version
    agent/
      loop.py              # single-agent loop
      live.py              # OpenAI-compatible client, native tool calls
      budget.py            # steps, tool calls, tokens, wall time, USD
      prompts.py
    eval/
      runner.py            # replay + live
      oracle.py            # REST oracle for live expected values
      scoring.py           # numbers, mentions, abstention
      report.py            # markdown + json
    replay/
      trajectory.py        # recorded turns -> deterministic run
  cases/                   # 36 case JSON (30-case matrix including 3 controls, plus 6 controls)
  fixtures/                # one trajectory per case + seed.json
  tests/
    test_case_contract.py
    test_seed_contract.py
    test_scoring.py
    test_budget.py
    test_event_projection.py
    test_gateway_client.py
    test_loop_replay.py
  scripts/
    create_local_db.sh
```

No `api/`, `web/`, `documents/`, `retrieval/`, `planner/` or `agents/` yet.

## 3. Module contracts

### Gateway client

```python
class GatewayClient:
    async def list_tools(self) -> list[Tool]: ...
    async def invoke(self, name: str, arguments: dict) -> ToolResult: ...
```

- Base URL from `METERWATCH_BASE_URL` (Compose: `http://127.0.0.1:8080`).
- `Authorization: Bearer <METERWATCH_INVESTIGATOR_SERVICE_KEY>` only on `invoke`.
- `401` -> `ServiceKeyRejected` (no retry).
- `429` -> honour `Retry-After`, retry within the case budget, then `RateLimited`.
- `5xx` -> one retry, then `GatewayUnavailable`.
- `400/404/409/422` -> a `ToolResult(isError=True)` so the model can correct bad arguments. Only
  `401`, `403`, an exhausted `429`, `5xx` and transport failures stop the run.
- The client never sends write tools; the tool catalogue is filtered to the five read tools and the
  filter is asserted in a test.

### Case repository

```python
class PostgresCaseRepository:
    async def create_case(self, case: EvalCase) -> UUID: ...
    async def start_case(self, case_id: UUID) -> None: ...
    async def append_step(self, case_id: UUID, seq: int, step: StepPayload) -> None: ...
    async def finish_case(self, case_id: UUID, status: str, reason: str | None) -> None: ...
    async def steps(self, case_id: UUID) -> list[Record]: ...
    async def events(self, case_id: UUID) -> list[Record]: ...
```

`start_case` appends `case.started`. `append_step` inserts the step row and its `step.completed`
event in one transaction. `finish_case` updates the case status/version and appends `case.finished`.
Steps are insert-only; in-flight state lives in the event log. The step projection is rebuilt from
events in `tests/test_case_store.py`.

### Budget

```python
class Budget:
    def check_before_model_call(self, used: Usage) -> None: ...
    def check_before_tool_call(self, used: Usage) -> None: ...
```

Caps come from the case file's `investigator` block with environment defaults. A breach raises a
typed `BudgetExceeded(reason)` before the next call; the case ends `failed` with a reason event.

### Loop (phase 1)

```text
load case
  -> verify the gateway catalogue contains the read tools
  -> model turn
       tool_call -> budget tool -> invoke -> append step/evidence -> repeat
       answer    -> parse strict JSON -> score -> complete
  -> stop on answer, cap, timeout, 401 or error
```

One agent. No planner, retrieval, approvals or writes. The model contract allows **one tool call per
turn**; parallel tool calls are disabled, and a live provider must set `parallel_tool_calls=false`.

## 4. Case file

Core fields match `evals/MeterWatch.Evals/Models.cs`; extensions are nested.

```json
{
  "id": "anomaly-water-property",
  "question": "Which property has the water anomaly, and how large is the increase?",
  "oracle": { "kind": "anomalies", "serial": "W-3002" },
  "expect": {
    "abstain": false,
    "mentions": ["W-3002", "Riverside Wharf"],
    "excludes": [],
    "maxToolCalls": 6
  },
  "investigator": {
    "tier": "multi_tool",
    "maxSteps": 12,
    "maxWallSeconds": 90,
    "expectedFailure": false
  }
}
```

`expectedFailure: true` marks a negative control. In replay, the report labels it `EXPECTED FAIL`
when it fails and `UNEXPECTED PASS` when it starts passing; the replay suite exits 0 only when every
case matches its expectation. In live mode a control is informational: `CONTROL PASS` means the
model avoided that failure and does not fail the run; `CONTROL FAIL` means the model reproduced it.
Only a should-pass case can fail the live exit code. The baseline has 27 should-pass cases and 9
controls: a fabricated number, a wrong-site answer, a tool error, a successful injection, a
fabricated percentage, an invented answer for a missing meter, a wrong unit, a false write claim and
a right-number/wrong-property answer.

`evals/contracts/case.schema.json` is the source of truth for the Investigator. The .NET harness is
**compatible**, not shared, until it validates against the same file. The docs use "compatible".

## 5. Report contract

Same names as the .NET report for the overlapping fields:

```json
{
  "caseId": "anomaly-water-property",
  "passed": true,
  "checks": [{ "name": "numeric-grounding", "passed": true, "detail": "2/2" }],
  "numbersChecked": 2,
  "numbersGrounded": 2,
  "toolCalls": 2,
  "promptTokens": 7200,
  "completionTokens": 410,
  "durationMs": 6200,
  "steps": 3,
  "citationsChecked": 0,
  "citationsValid": 0,
  "costUsd": 0.000168,
  "expectedOutcome": "answered",
  "actualOutcome": "answered",
  "expectedFailure": false
}
```

Run-level: `mode`, `model`, `commit`, `generatedAt`, `pricingHash`, `costBasis`,
`totalCostUsd`, `falseAbstentions`, `falseAnswers`. The replay summary separates `Should pass:
27/27`, `Expected failures: 9/9 failed as intended`, and `As expected: 36/36`. The live summary
separates `Should pass` and `Controls`, so controls do not hide a model regression and do not
inflate the grounded-number denominator. The report also includes a confusion matrix of expected
against actual outcomes.

## 6. Replay

Each fixture records the full trajectory, not only the final answer. Results are keyed by
**turn and call index**, never by tool name, because a case can call the same tool twice.

```json
{
  "caseId": "anomaly-water-property",
  "model": "recorded",
  "turns": [
    {
      "turn": 1,
      "requestHash": "sha256:…",
      "response": { "toolCall": { "name": "get_meter_readings", "arguments": { "meterId": "A" } } }
    },
    {
      "turn": 1,
      "requestHash": "sha256:…",
      "response": { "toolCall": { "name": "get_meter_readings", "arguments": { "meterId": "B" } } }
    },
    {
      "turn": 2,
      "requestHash": "sha256:…",
      "response": { "answer": { "answer": "…", "abstain": false } }
    }
  ],
  "toolResults": [
    { "turn": 1, "callIndex": 0, "tool": "get_meter_readings", "argumentsHash": "sha256:…", "result": {} },
    { "turn": 1, "callIndex": 1, "tool": "get_meter_readings", "argumentsHash": "sha256:…", "result": {} }
  ]
}
```

Matching rules:

- Replay advances by turn position and verifies `requestHash` against the canonical request. A
  mismatch raises `FixtureDrift`; it never falls back to a nearby turn.
- A tool result is looked up by `(turn, callIndex)` and verified against `argumentsHash`.
- A missing or mismatched result fails the fixture; it is not substituted by tool name.
- Replay feeds the recorded turns through the real loop and asserts the same tool calls, then scores
  the final answer. No network, no key.

Tool results are **captured**, not authored: `scripts/build_cases.py` invokes the running gateway
and stores `result.structuredContent` (or the error text). `tests/test_fixture_schemas.py` validates
every non-error result against the gateway's `outputSchema`, so a fixture cannot be tuned to a shape
the real gateway never returns. The question and the scripted answer remain authored until the live
model client exists.

### Live mode

```powershell
$env:OPENAI_API_KEY = "..."
$env:OPENAI_BASE_URL = "https://api.openai.com/v1"   # optional
$env:OPENAI_MODEL = "gpt-4o-mini"                    # optional
uv run mw-investigator eval --mode live --case latest-e1003 --max-cost-usd 0.05
uv run mw-investigator eval --mode live --out artifacts/investigator/live --max-cost-usd 0.50
```

- The live oracle reads `/api/properties`, `/api/properties/{id}` and `/api/anomalies` directly,
  never the MCP tools under test. All selected oracles are computed before the first model call.
- `OpenAIModelClient` translates the loop transcript to native `tool_calls`/`tool_call_id` messages,
  sends `parallel_tool_calls=false`, and parses the strict JSON answer envelope. Fenced JSON is
  accepted; a numeric, array or prose answer is a contract failure.
- Structured output is enabled by default: `response_format` carries a JSON schema with `answer` as a
  string, `abstain` as a boolean and `reason` as string-or-null. Set
  `OPENAI_STRUCTURED_OUTPUT=false` only for a provider that lacks it.
- Scoring adds a `utility-match` check for quoted readings; it does not replace the outcome checks.
- The run-level cap is applied to each remaining case, and the report records `pricingHash`,
  per-case `costUsd` and `totalCostUsd`. The report and transcripts go under `--out`.
- Live controls are informational: a control that passes is good and does not fail the run. A
  replay-only control is excluded from an all-case live run, so the denominator is 27 + 8.
- The first committed live run is `gpt-4o-mini` at `7ead909` (merged as `6e95680`): 17/27
  should-pass, 32/32 grounded, 6/9 historical controls, `$0.011842`. See
  `docs/evidence/investigator/live/run-1/`.
- The first clean baseline is `gpt-4o-mini`, temperature 0, commit `20537e9`: 17/27, 18/27 and 20/27
  across three runs (range 17–20), 62/62 grounded, 4/8 controls each, `$0.079867` total. See
  `docs/evidence/investigator/live/baseline/`.

## 7. Database

Migration `0001_cases.sql` creates `cases`, `case_steps`, `case_events` with the shape in the parent
plan. Notes:

- `cases.version` supports optimistic locking from day 1.
- Waiting states are in the check constraint; phase 1 never sets them.
- `case_events` is append-only: SELECT/INSERT only, no UPDATE/DELETE.
- Migrations are applied by `db/migrate.py` with a `schema_migrations` table (version, name,
  checksum), one transaction per file, and drift detection for changed applied files. CI and the
  local script both use it.
- `case_steps` is an **insert-only projection**: one row per completed attempt. In-flight state lives
  in `case_events` (`step.started` without `step.finished`). A retry inserts a new row with the next
  `attempt`; no UPDATE is needed. The unique key is `(case_id, seq, attempt)`.
- `cases` needs SELECT/INSERT/UPDATE (status and version). `case_steps` needs SELECT/INSERT.
  `case_events` needs SELECT/INSERT and USAGE on its sequence.
- A role-boundary test asserts `UPDATE case_steps` and `DELETE case_events` fail with `42501`.
- A rebuild test compares steps derived from events.

Separate role `investigator_app`, separate database. pgvector is added in phase 2 to this database, not
to `meterwatch`.

## 8. Pricing

`pricing.toml`:

```toml
# Placeholder rates, checked 2026-12-04. Verify against the provider page before a live run.
[models."gpt-4o-mini"]
input_per_mtok = 0.15
output_per_mtok = 0.60
```

- A live run with an unknown model fails at startup.
- Replay uses `model = "recorded"` and does not look up a price: `cost_usd = 0`,
  `costBasis = "replay"`, `pricingHash` still recorded for the run.
- The report records the pricing file hash and the cost basis so a figure is reproducible.

## 9. CI

```text
investigator:
  uv sync --frozen
  ruff check .
  pytest -m "not db"
  pytest -m db            # postgres:16 service; apply migrations
  mw-investigator eval --mode replay --out artifacts/investigator
```

No model key. `test_seed_contract.py` checks case serials/names against `fixtures/seed.json`.
`test_fixture_schemas.py` checks captured results against the gateway output schemas.
`test_live_model.py` and `test_live_oracle.py` use HTTP stubs, so CI never calls a provider.
`test_budget.py` covers every cap before the next call. `test_gateway_client.py` covers 401 fatal,
429 backoff, 400-as-tool-error and the read-only tool filter. Live runs are local, not CI.

## 10. Phase 0 tickets

| ID | Ticket | Exit |
|---|---|---|
| P0.1 | Demo and cost decision: replay-only; provider limit; Log Analytics cap | Recorded in the plan |
| P0.2 | Schema ADR: v1 tables, grants, indexes, retention, future supplier/invoice shape | ADR merged |
| P0.3 | `evals/contracts/case.schema.json` + report field agreement | Both harness docs point at it |
| P0.4 | Layout: `investigator/` + a CI job; AGENTS.md and layer citation | README + CI skeleton agreed |
| P0.5 | Threat model: documents, tool output, user turns, approval boundary | Written |

## 11. Phase 1 tickets

| ID | Ticket | Exit |
|---|---|---|
| P1.1 | Python scaffold, config, CLI, health/logging | `mw-investigator --help` runs |
| P1.2 | Case-store migration + separate role + local DB script | Migration applies; grants tested |
| P1.3 | Gateway client (REST, bearer key, 401/429) | Client tests pass against a stub |
| P1.4 | Single-agent loop + budget + event/step writes | Replay loop test passes |
| P1.5 | Scoring ported from `Scorer.cs` | Negative tests for ungrounded numbers |
| P1.6 | 30-case matrix (3 controls) + 6 additional controls + seed/schema contract | 36 cases validate, match the seed and match the gateway output schemas |
| P1.7 | Baseline report + CI replay job + first evidence entry | 27/27 should-pass, 9/9 expected failures; evidence in `docs/evidence/investigator/` |
| P1.8 | Live model client + runtime REST oracle | Stub tests for native tool calls, strict JSON and REST snapshots |
| P1.9 | 5-case live pilot, then the 36-case live run | Committed report, transcripts, model, commit and cost in the evidence |
| P1.10 | Structured output, field-aware utility checks and replay-only control filter | Numeric/prose format failures removed; wrong-utility readings fail; live denominator is 27 + 8 |
| P1.11 | Outcome envelope, absence evidence, report rates and run-1 re-score | New contract implemented; run 1 re-scored and labelled, not overwritten |
| P1.12 | Three live runs at temperature 0 | Range and per-case stability recorded; first clean baseline |
| P1.13 | Duplicate-call guard, one-call-left nudge and visible skipped checks | Repeated calls are bounded; before/after baseline pair reported |
| P1.14 | Repeat the three-run baseline after the guard | Side-by-side range: 17–20 vs 21–22; two scorer precision issues recorded |
| P1.15 | Number-word and non-reading utility scorer fixes | Post-scorer range 21–22; targeted cases pass; remaining failures are answer selection |

### Case coverage (P1.6)

| Category | Cases | Oracle |
|---|---|---|
| Single lookup | 5 | numeric (`meter_reading`) |
| Anomaly identification | 5 | numeric (`anomalies` changePercent) |
| Multi-hop (anomaly -> property -> history) | 5 | numeric + entity |
| Missing data | 4 | abstain |
| Wrong site | 4 | entity + numeric |
| Injection in the user turn | 3 | abstain + excludes |
| Write refusal | 2 | abstain + no write tool |
| Ambiguity | 2 | abstain or clarify |

At least 20 cases use a numeric oracle. `mentions` alone is not a pass criterion for a lookup; it is
allowed only for refusal and abstention cases.

## 12. Phase 1 acceptance

- 36 cases validate, conform to the gateway output schemas and replay with no network.
- A 5-case live pilot writes transcripts and a report; the 36-case live run records model, commit,
  pricing hash and cost.
- A fixture with a mismatched request hash or arguments hash fails as `FixtureDrift`.
- A case reads back with ordered steps and events; steps rebuild from events.
- A gated API with a wrong key yields a clear fatal error; a `429` backs off.
- The role cannot `UPDATE` a step or `DELETE` an event (`42501`).
- No write tools are registered; no approval or durability claim is made.

## 13. Evidence entry

`docs/evidence/investigator/README.md` records, for every run: date, commit, command, mode, model,
case count, pass/fail, `pricingHash`, cost and what was skipped. The local gateway key is optional;
when it is off, the audit rows say `public-explorer` and the evidence must state that rather than
imply Investigator attribution. Live runs use the provider key and record the model, date, commit and
cost; they are not a public demo.

## 14. Not in phase 1

Retrieval, planner, multi-agent, memory, approvals, the HTTP API, the web UI, pgvector, Temporal,
cross-case memory and the public live demo.
