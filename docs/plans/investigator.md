# Meter Watch Investigator

- Status: phase 1 in progress (contract, case store, gateway client)
- Relationship: a second service on top of the existing Meter Watch API and MCP gateway. The current
  repo stays the audited tool layer; this adds the investigation layer.
- Depends on: the existing phase 5 MCP boundary (gateway, allowlisted tools, per-call audit,
  preview/confirm writes)
- Workspace: `docs/plans/investigator-scaffold.md` (exact tree, schema, phase 0/1 tickets)
- Prerequisite: `docs/plans/investigator-prerequisite-gateway-service-key.md`

## 1. Claim

> Anomalies become durable, approval-gated investigations that survive a crash, and the value of each
> agent layer is measured against a single-agent baseline.

The portfolio point is not "more agents". It is that the investigation is real, the side effects are
approved, the tool boundary stays intact, and the ablations are honest.

## 2. Settled decisions

- **Transport is the API MCP gateway**, not the sidecar. `Mcp__ServerUrl` is `http://localhost:8081`
  inside the API Container App; a separate service cannot reach it. The gateway
  (`/api/mcp/tools`, `/api/mcp/tools/{name}/invoke`) is internal, audited and allowlisted.
- **A gateway service identity, not a read gate.** `Features:InvestigatorServiceKey` is sent as
  `Authorization: Bearer`. A matching key sets actor and source to `investigator`; a present-but-wrong
  key is `401`; an absent key keeps the public `public-explorer` path. `GET /tools` stays ungated.
  The key does not protect the plain REST oracle reads.
- **Service rate-limit partitions.** Both the global `/api` limiter and the `"mcp"` policy get a
  separate `investigator` partition when the key matches, so an eval cannot drain the public bucket.
- **Approval is a decision record, not a token.** The confirmation token lasts 5 minutes (max 30).
  The case store persists a proposal; approval records the decision; execution re-runs preview and
  confirms immediately.
- **Deterministic checks before model checks.** Numbers and citations use rules ported from
  `evals/MeterWatch.Evals/Scorer.cs`. A model is used only for "does this evidence support this
  sentence", on a sample.
- **Fixed pipeline before router.** Phase 5a is Analyst -> Researcher -> Drafter -> Verifier with
  explicit handoff contracts. The ablation is single agent vs pipeline. A router is added only if
  routing is the measured bottleneck, with a routing-accuracy metric.
- **Structured evidence crosses agent boundaries.** `EvidenceItem` with provenance, never raw
  document text. Retrieved text is data, not instructions.
- **Events are the source of truth.** `case_events` is authoritative; `case_steps` is a projection
  written in the same transaction and rebuilt in a test.
- **No speculative tables.** v1: cases, steps, events (migration 0001). Documents/chunks in phase 2.
  Proposals in phase 4. Suppliers/invoices are documented, not created, until cross-case memory.
- **Postgres state machine, not Temporal.** The proof is kill, resume, one action, no duplicate audit.
- **Python for the Investigator; separate harnesses.** The .NET harness stays for the API. The case
  core fields are **compatible**, not shared, until one JSON Schema validates both.
- **Replay-only public demo.** Live runs are local/CI with a key and a budget.
- **Layers.** Layer 1 (strict JSON, budgets), 2 (deterministic grounding), 3 (allowlist, audit),
  5 (approval), 7 (evals), 8 (service credentials). Memory (4) and documents (6) are out of phase 1.

## 3. Architecture

```text
Web (cases, timeline, approvals, replay)
        |
Investigator API (phase 4; CLI in phase 1)
        |
Postgres case state machine + outbox
   |-- Planner / Supervisor        (phase 3+)
   |-- Analyst   -> API MCP gateway (internal ingress, bearer service key)
   |-- Researcher -> Postgres + pgvector over the corpus
   |-- Drafter   -> draft store only
   |-- Verifier  -> deterministic numbers/citations + sampled support check
        |
Approval (human) -> proposal -> re-preview -> confirm -> existing write flow
        |
OpenTelemetry + cost ledger + eval harness
```

The Investigator database is separate (`investigator`), with its own role and no access to the
`meterwatch` tables. Meter data comes only through the gateway.

## 4. Data model (v1)

```sql
create table cases (
  id uuid primary key,
  external_ref text not null unique,
  property_id uuid,
  meter_id uuid,
  status text not null check (status in
    ('created','running','waiting_approval','waiting_event','completed','failed','cancelled')),
  version int not null default 0,
  budget jsonb not null,
  created_at timestamptz not null default now(),
  updated_at timestamptz not null default now()
);

create table case_steps (          -- projection of case_events
  id uuid primary key,
  case_id uuid not null references cases(id),
  seq int not null,
  kind text not null,
  agent text not null,
  status text not null,
  attempt int not null default 1,
  input jsonb,
  output jsonb,
  prompt_tokens int,
  completion_tokens int,
  cost_usd numeric(10,6),
  started_at timestamptz,
  finished_at timestamptz,
  unique (case_id, seq)
);

create table case_events (         -- source of truth, append-only
  id bigserial primary key,
  case_id uuid not null references cases(id),
  seq int not null,
  type text not null,
  payload jsonb not null,
  created_at timestamptz not null default now(),
  unique (case_id, seq)
);
```

Phase 2 adds `documents` and `document_chunks` (pgvector). Phase 4 adds `proposals`.

## 5. Gateway contract

| Call | Auth | Audit |
|---|---|---|
| `GET /api/mcp/tools` | none (internal ingress) | none |
| `POST /api/mcp/tools/{name}/invoke` | optional `Authorization: Bearer <service key>` | actor/source `investigator` when matched, else `public-explorer`/`explorer` |

- Wrong service key: `401`, fatal for the client.
- `429`: retry with backoff; never treat as a case failure without a retry budget.
- Key absent or not configured: existing public behaviour. A Bearer header is ignored when the key is
  unset.
- Both limiters partition `investigator` separately: `ServiceApiPermitLimit` (default 600/min) and
  `ServiceMcpPermitLimit` (default 300/min). The limiter is in-memory per replica; the demo runs one.

## 6. Evaluation

- 30–40 cases in four tiers; phase 1 covers tiers 1–2.
- Case core fields match the .NET harness: `id`, `question`, `oracle`, `expect.abstain`,
  `expect.mentions`, `expect.excludes`, `expect.maxToolCalls`.
- Investigator extensions: `investigator.tier`, `investigator.maxSteps`, citation expectations.
- Report fields match the .NET names plus optional `steps`, `citationsChecked`, `citationsValid`.
- Contract file: `evals/contracts/case.schema.json`. Until both harnesses validate against it, the
  docs say compatible, not shared.
- Ablations: single vs pipeline, planner vs none, retrieval vs none, verifier on/off; 3 repeats on
  the headline comparison. Pre-register the metric before each run.
- CI replay only; live runs manual with a provider limit.

## 7. Phases

| Phase | Deliverable | Exit |
|---|---|---|
| 0 | Decisions, schema ADR, contract, layout, threat model | Limits set; ADR/contract merged |
| 1 | Case store, gateway client, single-agent loop, 36 cases, live clients | Replay in CI; live run evidence |
| 2 | Corpus, hybrid retrieval, citations, injection docs | Recall/citation/injection numbers |
| 3 | Planner, re-planning, caps | Plan ablation |
| 4 | State machine, checkpoints, approvals, kill/resume | Kill test passes in CI |
| 5 | Deterministic verifier, fixed pipeline, ablations | Ablation table; negative results kept |

Phases 0–4 before multi-agent. Phase 1 is a CLI, not a web service.

## 8. Known limits

- The sidecar is not reachable cross-app; deployed live runs use the gateway.
- The model contract allows one tool call per turn. Parallel tool calls are disabled; a live provider
  must set `parallel_tool_calls=false` rather than silently dropping extra calls.
- Plain non-percent numbers ground against any number in the tool results, not a named field; the
  percentage rule is item-scoped. Field-aware grounding is a later refinement.
- The rate limiter is per replica; N replicas multiply the service cap.
- `GET /tools` and the REST oracle reads stay on the public IP bucket. The service key is sent only
  on `invoke`, so those calls can share an address under internal ingress. Acceptable at 36 cases;
  noted, not solved.
- Phase 1 local runs have the service key off, so their audit rows say `public-explorer`. The
  committed live run says so; the live model call uses a provider key, not the gateway key.
- The first clean baseline is `gpt-4o-mini` at temperature 0, commit `20537e9`: 17/27, 18/27 and
  20/27 across three runs (range 17-20), 62/62 grounded, 4/8 controls each, `$0.079867` total. One
  model; not a quality ranking or a model comparison.
- The duplicate-call guard and one-call-left nudge are harness changes, so the next live baseline is
  an "after" for that range, not a continuation of it.
- The after baseline at `7fddaaf` is 21–22/27, with 0/16 false abstentions and 2/9 false answers.
- The two scorer precision issues (`one` vs `1`, and a utility check on a non-reading question) were
  fixed at `8058ef9`. The post-scorer baseline is also 21–22/27: both targeted cases now pass, but
  `unknown-meter` regressed and `anomaly-baseline` became flaky. The scorer gained no model
  improvement. The next step is the answer-selection/contract wording, not another scorer change.
- The old run's 17/27 and its 15/27 re-score are historical and not comparable to the clean range.
- `subject` is schema-enforced in live mode, but the replay fixtures and the old run predate it.
- The public demo is replay-only; kill/resume evidence comes from CI.
- The REST oracle reads are unauthenticated and internal; the service key covers the gateway only.
- No live-model result is committed without a model, date, commit and skipped checks.

## 9. Open question: the phase 4 write credential

The read service key is identity, not write authorization. The direct preview/record endpoints
require `Features:WritesEnabled`, a write key when `RequireWriteKey` is true, and no proxy marker; the
Explorer invoke route additionally requires `ExplorerWritesEnabled`. The read key cannot and must not
satisfy these.

Options:

- **A.** The Investigator holds a dedicated write key and calls the direct preview/record endpoints.
  Simple, but the service can write without a human approval; the approval record is the only
  control.
- **B.** Meter Watch exposes an approval executor that accepts an approved proposal and performs the
  write with the existing write credential. The Investigator never holds it. A new Meter Watch
  surface, stronger separation.
- **C.** A human approves in the private web UI and the existing flow writes. Narrowest, but ties
  execution to a browser session.

Recommendation: **B**, decided in the phase 4 ADR before phase 4 starts. Phase 1 has no writes.

## 10. Cut for v1

Cross-case memory (and supplier/invoice tables), a second model size, managed Temporal, a router, and
a public live-model demo. Retrieval, durability, the verifier and the ablations stay.

Cost planning and controls are in the scaffold and the earlier cost review; the short version is:
replay CI, a provider spend limit, small models for routine steps, batch where possible, a Log
Analytics daily cap, and a lean hosting footprint.
