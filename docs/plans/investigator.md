# Meter Watch Investigator

- Status: proposed; **not started**
- Relationship: a second service on top of the existing Meter Watch API and MCP sidecar. The current
  repo stays the audited tool layer; this adds the investigation layer.
- Depends on: phase 5 (MCP over HTTP, allowlisted tools, per-call audit, preview/confirm writes)
- Decision record for this plan: the revisions in "Settled decisions" below

## 1. Claim

> Anomalies become durable, approval-gated investigations that survive a crash, and the value of each
> agent layer is measured against a single-agent baseline.

The portfolio point is not "more agents". It is that the investigation is real, the side effects are
approved, and the ablations are honest.

## 2. Settled decisions

These came out of the design review and change the original sketch:

- **Approval is a decision record, not a token.** The existing confirmation token is bound to
  meter/date/value and expires after 5 minutes (max 30). A case that waits days cannot hold one. The
  case store persists a *proposal*; approval records the decision; execution re-runs preview and
  confirms immediately, then writes the audit row.
- **Deterministic checks before model checks.** Numbers and citations are verified with the rule set
  already proven in `evals/MeterWatch.Evals/Scorer.cs`: extract numbers, require each to appear in
  captured evidence, allow only explicitly derived percentages. A model is used only for
  "does this evidence support this sentence", on a sample.
- **Fixed pipeline before router.** Phase 5a is a fixed pipeline: Analyst -> Researcher -> Drafter ->
  Verifier, with explicit handoff contracts. The ablation is *single agent vs pipeline*. A router is
  added only if the trace shows routing is the bottleneck, and then the ablation gains a
  routing-accuracy metric. The two are not mixed.
- **Structured evidence crosses agent boundaries, never raw document text.** Retrieved text is data
  with provenance, not instructions. The Researcher cannot influence the Drafter by quoting an email
  at it; it can only add an `EvidenceItem` with a source.
- **No speculative tables.** v1 creates cases, steps, events, proposals, documents and chunks.
  Suppliers and invoices are documented as the future memory shape but are not created until
  cross-case memory is in scope. Every new API-visible table needs a `DatabaseRoleProvisioner` grant
  and the migration checklist.
- **Postgres state machine, not Temporal.** The proof is "kill the worker, resume, no duplicate
  action". A state machine with an outbox shows the control flow directly and keeps the stack small.
- **Python for the Investigator, but not a shared harness.** The Investigator is Python with the raw
  provider SDK. The existing .NET eval harness stays for the API. Both emit the same **case and
  report contract** (below) so results compare; that is a JSON contract, not a code bridge.
- **Public demo is replay-only.** A multi-day case cannot live on the short-lived Azure demo. The
  public site serves recorded case replays; live runs happen locally/CI with a key and a budget.

## 3. Architecture

```text
Web (cases, timeline, approvals, replay)
        |
Investigator API (Python)
        |
Orchestrator: Postgres case state machine + outbox
   |-- Planner / Supervisor (phase 3+)
   |-- Analyst  ---> Meter Watch MCP `POST /mcp` (existing, audited, allowlisted)
   |-- Researcher --> Postgres + pgvector over the document corpus
   |-- Drafter   ---> draft store only
   |-- Verifier  ---> deterministic numbers/citations + sampled model support check
        |
Approval (human) -> proposal -> re-preview -> confirm -> existing write flow
        |
Tracing (OpenTelemetry) + cost ledger + eval harness
```

Tables in v1:

| Table | Purpose |
|---|---|
| `cases` | id, meter/property, status, budget, created/updated, current step |
| `case_steps` | step id, case, kind, agent, status, attempt, input/output refs, timings, cost |
| `case_events` | append-only: created, step started/finished, evidence added, plan revised, approval requested/granted, resumed, cancelled |
| `proposals` | exact action payload, status, approver decision, executed audit id |
| `documents` | id, title, kind, supplier?, effective dates, checksum |
| `document_chunks` | document, section locator, text, embedding |

`case_events` is the replay source and the kill/resume record. Tool calls keep the existing audit
event; the Investigator passes a case/step correlation id and a distinct actor.

## 4. Eval contract

Case file (same shape in both harnesses):

```json
{
  "id": "tariff-change-or-billing-error",
  "tier": "retrieval",
  "question": "Is the E-1001 spike a tariff change or a billing error?",
  "oracle": { "kind": "meter_reading", "serial": "E-1001" },
  "expect": {
    "abstain": false,
    "mentions": ["E-1001", "tariff"],
    "excludes": ["leak confirmed"],
    "maxSteps": 12
  },
  "fixtures": {
    "toolResults": "fixtures/tariff-change/tools.json",
    "documents": "fixtures/tariff-change/docs.json"
  }
}
```

Report fields (same names in both harnesses): `caseId`, `tier`, `passed`, `checks[]`,
`numbersGrounded`, `numbersChecked`, `citationsChecked`, `citationsValid`, `steps`, `promptTokens`,
`completionTokens`, `durationMs`; plus run-level `mode`, `model`, `commit`, `generatedAt`.

This contract is written before phase 1 code so the .NET harness can adopt the fields without a
rewrite.

## 5. Phases

### Phase 0 — decisions (1–2 days)

- P0.1 Decide replay-only public demo vs persistent environment; set the provider spend limit and a
  Log Analytics daily cap.
- P0.2 Schema ADR: v1 tables, grants, audit actor/correlation, indexes, retention. Document the future
  supplier/invoice shape without creating it.
- P0.3 Write the case/report JSON contract and add it to `evals/` docs.
- P0.4 Choose the layout: `investigator/` in this repo (recommended for the first version) vs a
  separate repo. Record the CI cost of a second language.
- P0.5 Threat model: injection through documents, tool output and user turns; the approval boundary;
  what each agent can and cannot do.

Exit: the five decisions are in the plan/ADR and the spend limit exists.

### Phase 1 — foundations (2–3 weeks)

- P1.1 Python service scaffold, config, health, structured logging.
- P1.2 Case-store migrations and runtime-role grants.
- P1.3 MCP JSON-RPC client: `initialize`, `tools/list`, `tools/call`, bounded timeouts, typed errors.
- P1.4 Single-agent loop with per-case budgets, retries, cancellation and audit correlation.
- P1.5 30 cases (tiers 1–2) and a baseline report.
- P1.6 Replay/report writer using the shared contract.

Exit: 30 cases scored; the baseline is committed; CI runs replay only.

### Phase 2 — retrieval (2–3 weeks)

- 40 synthetic documents, including a stale tariff superseded by a newer one, two contradictory
  clauses, and an email containing instructions.
- 30 labelled questions written **before** the retrieval service.
- Hybrid search (vector + keyword), section-preserving chunks, mandatory citations.
- Metrics: recall@k, citation accuracy, abstention on unanswerable questions.
- Injection suite: hijack rate per agent.

Exit: recall/citation/injection numbers reported; no retrieval-only agent has a tool.

### Phase 3 — planning (2 weeks)

- Structured plan: steps, dependencies, expected evidence, agent/tool per step.
- Re-plan on failure or contradiction; every revision stored as a `case_event`.
- Hard caps: steps, tokens, wall time.
- Ablation: planner vs no planner, pre-registered metric.

Exit: plan-validity and plan-followed numbers, plus one re-plan trace.

### Phase 4 — durability (2–3 weeks)

- Postgres state machine + outbox, idempotent steps, checkpoints after each step.
- Approval pause and resume; cancel; escalation on timeout.
- Kill-and-resume test in CI: terminate the worker mid-case, restart, assert one action and no
  duplicate audit row.
- Replay from `case_events`.

Exit: the kill test passes; a replayed case matches the live timeline.

### Phase 5 — verifier and multi-agent (3–4 weeks)

- 5a: deterministic verifier for numbers/citations; sampled model support check; failure reasons.
- 5b: fixed pipeline (Analyst -> Researcher -> Drafter -> Verifier) with handoff contracts.
- Ablations: single vs pipeline, verifier on/off; 3 repeats on the headline comparison.
- If routing is measured as the bottleneck, add a router and a routing-accuracy metric.

Exit: ablation table and injection results, with negative results kept.

## 6. Cost controls

- CI never calls a live model; replay fixtures only.
- Provider spend limit set in phase 0; the Azure budget alert does not see model spend.
- Small model for specialist steps; stronger model only for planner/verifier.
- Batch API where available; prompt caching for stable prompts.
- 10–15 cases during development; full runs at milestones.
- Log Analytics daily cap; reuse the existing environment or scale to zero; tear down between demos.

Planning estimates (see the cost review): lean **$120–270**, typical **$350–800**, heavy **$1,000+**
over three months. Add 30–50% to model calls for retries.

## 7. Cut for v1

- Cross-case memory (and its supplier/invoice tables).
- A second model size.
- Managed Temporal.
- A multi-agent router.
- A public live-model demo.

These are the first things to drop if time runs short. Retrieval, durability, the verifier and the
ablations stay.

## 8. Risks

- **Scope.** The plan is still large; phases 1–4 are the minimum credible story.
- **Token TTL.** Any approval design that assumes a long-lived token will fail at phase 4.
- **Injection through evidence.** Structured `EvidenceItem`s and provenance are the mitigation; test
  it with planted documents.
- **Schema/grants.** New tables are the easiest way to break the runtime role; follow the ADR 0005
  checklist in the same change.
- **Demo persistence.** Replay-only is the safe default; a persistent case store is a separate cost
  and retention decision.
- **Judge calibration.** If an LLM judge is used, label ~30 answers by hand and report agreement.
