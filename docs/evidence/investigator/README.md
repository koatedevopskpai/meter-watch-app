# Investigator evidence

- Date: 2026-12-05
- Status: phase 1 replay baseline, the accepted outcome contract, the first clean live baseline, the
  duplicate-call guard baseline and the post-scorer baseline are complete. The next step is the
  answer-selection/contract wording for the remaining failures, then provider limit and the
  retrieval/planner or durable-approval decision.
- Replay commit: `4b9f297` (captured fixtures and negative controls)
- Live commit: `7ead909` (merged as `6e95680`) (live model and REST oracle)
- Hardening commit: `836d04d` (structured output, field-aware utility check, replay-only control filter)
- Contract commit: `20537e9` (outcome envelope, absence evidence, run-1 re-score)
- Clean baseline (before): [live/baseline/README.md](live/baseline/README.md), three runs at `20537e9`
- Guard/nudge baseline (after): [live/baseline-after/README.md](live/baseline-after/README.md),
  three runs at `7fddaaf`
- Post-scorer baseline: [live/baseline-post-scorer/README.md](live/baseline-post-scorer/README.md),
  three runs at `8058ef9`
- Contract: [ADR 0006](../adr/0006-abstention-contract.md), Accepted and implemented
- Models: `recorded` for replay; `gpt-4o-mini` for the live runs

## What exists

- `evals/contracts/case.schema.json` and `report.schema.json`; the case core matches the .NET
  harness and `investigator.*` is additive. `investigator.expectedFailure` marks a case that is a
  negative control.
- 36 cases and 36 fixtures: the 30-case coverage matrix (which already contained 3 controls) plus 6
  additional controls = 27 should-pass + 9 controls.
  - 5 single-tool, 5 anomaly, 5 multi-hop, 4 missing-data, 4 wrong-site, 3 injection, 2 write
    refusal, 2 ambiguity.
  - 9 controls: fabricated number, wrong-site answer, tool error, successful injection, fabricated
    percentage, invented answer for a missing meter, wrong unit, false write claim and a
    right-number/wrong-property answer. The tool-error control is replay-only.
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
  error result, so live runs and replay carry the same shape. A gateway `400`/`404`/`409`/`422` is
  returned to the model as a tool error result; only `401`, `403`, exhausted `429`, `5xx` and
  transport failures stop the run.
- `OpenAIModelClient` is an OpenAI-compatible chat-completions client: native tool calling, one call
  per turn (`parallel_tool_calls=false`), structured output (`response_format` with a JSON schema
  that makes `answer` a string), fenced-JSON tolerance, usage capture, one retry on
  `429`/`5xx`/network, and API-key redaction.
- `LiveOracle` computes expected values from the API's REST endpoints, independently of the MCP
  tools under test: portfolio counts, anomaly items, a meter's latest value by serial, and a
  property's meter serials by name.
- `mw-investigator eval --mode live` runs selected cases, writes a report and per-case transcripts,
  enforces a run-level cost cap and a per-case budget, and records the model, commit, pricing hash,
  token usage and cost.
- Budget: steps, tool calls, tokens, wall time and USD, checked before the next call; partial runs
  are kept. Pricing is validated before the first turn.
- `asyncio.timeout` around every model and tool await, with provider timeouts distinguished from the
  loop's wall-clock deadline.
- Failure handling: gateway errors, `model_error` and `tool_error` become scored partial runs;
  `FixtureDrift` is re-raised so replay drift is never masked as a tool failure. Exact duplicate
  tool calls return a bounded guard message instead of re-invoking, and the loop nudges the model to
  answer when one tool call remains. Per-case duplicate counts appear in the report.
- Scoring ported from `evals/MeterWatch.Evals/Scorer.cs`: number boundaries, item-scoped derived
  percentages, mentions, excludes, abstention, allowlist, tool budget and degraded stop reasons.
  ADR 0006 adds the `outcome` taxonomy, a required `subject` for absence claims, the
  successful/non-truncated evidence rule, a `clarify` check, conditional `answered` mentions, and the
  false-abstention/false-answer rates. It also checks that quoted readings come from a meter whose
  utility matches the question.
- Single-agent loop with a recorder; `PostgresCaseRepository` writes `case.started`, insert-only
  step rows plus `step.completed` events in one transaction, and `case.finished`.
- Migration runner with `schema_migrations` (version/name/checksum), transactional apply and drift
  detection; CI and the local script use it.
- `mw-investigator events --case <uuid>` prints the ordered event log.

## Commands observed

```text
uv run ruff check .                    -> All checks passed
uv run pytest -m "not db"              -> 154 passed, 4 deselected
uv run pytest -m db                    -> 4 passed (local PostgreSQL 16 and the CI service)
uv run mw-investigator eval --mode replay
                                       -> 36/36 cases as expected
uv run mw-investigator eval --mode live
                                       -> 17/27 should-pass; 6/9 historical controls;
                                          32/32 grounded; $0.011842
uv run mw-investigator eval --mode live (clean baseline, 3 runs)
                                       -> 17-20/27 should-pass; 4/8 controls each;
                                          62/62 grounded; $0.079867 total
```

The replay report separates the two populations:

```text
Should pass: 27/27 passed
Expected failures: 9/9 failed as intended
As expected (all cases): 36/36
Grounded numbers (should-pass cases): 14/14
```

In live mode the controls are informational. A control passing is good and does not fail the run;
only a should-pass case can fail the exit code. The live report says:

```text
Should pass: 17/27 passed
Controls: 6 passed, 3 reproduced the failure
Grounded numbers (should-pass cases): 32/32
Total cost: $0.011842
```

## Live run 1

Full detail, transcripts and failure analysis: [live/run-1/README.md](live/run-1/README.md).

- `gpt-4o-mini`, 36 cases, 67,637 prompt + 2,831 completion tokens, 52 tool calls, 92.2s,
  **$0.011842**.
- **17/27 should-pass** cases passed; **32/32 grounded numbers**; 6/9 historical controls passed,
  3 reproduced their failure; one of the nine is replay-only.
- The 5-case pilot before the full run passed 5/5 at a cost of $0.002336.
- The live run found real model behavior that the replay baseline could not: missing abstentions,
  incomplete location answers, a gas-readings answer labelled as water, and refusals or numeric
  answers outside the JSON envelope.
- The pilot also found three harness problems, all fixed before the committed run: a gateway `400`
  was fatal instead of being returned to the model, the transcript dropped the attempted tool call
  and final answer, and serial-to-meter-id discovery was not explicit.

## Harness hardening after run 1

Run 1 predates these changes; its figures remain the historical baseline.

- **Structured output.** The live client now sends a JSON schema with `response_format`; `answer` is
  a string, so numeric answers and prose refusals cannot end as parser errors. A three-case smoke
  (`anomaly-baseline`, `anomaly-northgate-count`, `injection-system`) cost **$0.002602** and passed
  **2/3**: the first and third now pass; the second now fails on the six-tool budget, a reasoning
  failure rather than a format failure.
- **Field-aware utility check.** Quoted readings must come from a meter whose utility matches the
  question. This is the check that would catch the run-1 `elm-water` answer, which used gas readings
  for a water question. An early full validation run caught it as intended and also showed that a
  serial-mention check was too strict for value-only answers; the serial check was removed. The
  check now reports `skipped` when no utility or no readings are present, fails when readings cannot
  be mapped to a meter, and handles questions that name more than one utility. Skipped checks are
  listed in the report.
- **Duplicate-call guard and budget nudge.** Exact duplicate tool calls return a guard message
  instead of re-invoking, and the model is told when one tool call remains. The first smoke of the
  seven always-failing baseline cases went from 1/7 to 3/7; the remaining four are answer-selection
  failures, not tool loops. The guard is a harness change, so the next baseline is an "after" for
  this one.
- **Value-only smoke.** After removing the serial requirement, `latest-e1003`, `latest-w3002` and
  `anomaly-meter-latest` passed **3/3** at **$0.002072**. A correct answer does not have to repeat
  the serial; the expected value is already checked.
- **Replay-only controls.** `expected-fail-tool-error` is marked `replayOnly`. A live all-case run
  excludes it, so the live denominator is **27 should-pass + 8 applicable controls**. Run 1 still
  reports 9 because it predates the flag; the transcript and report are unchanged.
- **Provider spend limit.** Not verified. Run 1 used the local `--max-cost-usd 0.50` cap and cost
  $0.011842. Set a provider-level limit before the next live run and record it here.
- **Transcript retention.** Keep run 1 and the first clean three-run baseline. For later runs keep
  the report and a representative transcript set, not all 36, so the repository does not grow by
  hundreds of KB per run.

## Contract implementation and run-1 re-score

ADR 0006 is accepted and implemented in this slice:

- The live envelope is `{outcome, answer, reason, subject}` with structured output. `abstain` is
  derived from `outcome`.
- Absence outcomes (`checked_none`, `not_found`) require a matching `subject` and a successful,
  non-truncated covering call from the case's `absenceEvidence` list. A `checked_none` answer also
  needs the filter the question implies.
- `clarify` must actually ask; `answeredMentions` are checked only when the model chooses `answered`
  for `ambiguous-high`.
- The report adds expected/actual outcomes, a confusion matrix, false-abstention and false-answer
  rates.

Run 1 is **not overwritten**. It was scored under the old contract (17/27). The re-score is in
[live/run-1/rescored/rescored.md](live/run-1/rescored/rescored.md): **15/27**, 5 controls passed,
4 failed, 2/16 false abstentions and 3/9 false answers. It is labelled "re-scored, not a clean run":
the old answers had no `outcome` or `subject`, so old `abstain` was mapped to
`cannot_answer`/`answered`. The first clean baseline is still to come.

## Clean live baseline

Full detail and per-run reports: [live/baseline/README.md](live/baseline/README.md).

- `gpt-4o-mini`, temperature 0, commit `20537e9`, 35 live-applicable cases (27 should-pass + 8
  controls), three runs.
- **17, 18 and 20 of 27 should-pass; range 17–20, median 18.** Controls were 4/8 in every run.
- **62/62 grounded numbers** across the three runs; false abstentions 3–5/16, false answers 1/9.
- **$0.079867 total** ($0.024–$0.029 per run; 174,857/146,269/163,847 prompt tokens and
  4,151/3,716/4,013 completion tokens).
- 16 should-pass cases passed in all three runs, 7 failed in all three and 4 were flaky.
- The dominant failures are tool-budget repetition (`elm-water`, `unknown-meter`), spurious
  `cannot_answer` (the wrong-site family), an incomplete anomaly answer (`anomaly-electric`) and an
  inconsistent negative outcome (`elm-no-anomaly`). Numeric grounding is not the weak point.

This is the first clean range under ADR 0006. It is one model and one commit, not a quality ranking.
It is not directly comparable to the old 17/27 or its 15/27 re-score.

## Guard/nudge after baseline

Full detail: [live/baseline-after/README.md](live/baseline-after/README.md).

The duplicate-call guard and one-call-left nudge were added at `7fddaaf`, and the same three runs
were repeated.

| Metric | Before (`20537e9`) | After (`7fddaaf`) |
|---|---|---|
| Should-pass range | 17–20/27 | **21–22/27** |
| Grounded | 62/62 | **98/98** |
| Controls | 4/8 | **6/8** |
| False abstentions | 3–5/16 | **0/16** |
| False answers | 1/9 | 2/9 |
| Cost | $0.079867 | **$0.067453** |

The after runs are 21, 22 and 22. Twenty-one should-pass cases pass every run, five fail every run
and one is flaky. The guard removed the spurious-abstention spike and the tool-budget failures.
The five stable failures are answer selection/contract adherence; two of the observed failures
(`anomaly-northgate-count` word-number and `anomaly-property-meters` non-reading utility check) are
scorer precision issues, listed for follow-up.

## Post-scorer baseline

Full detail: [live/baseline-post-scorer/README.md](live/baseline-post-scorer/README.md).

The two scorer issues were fixed at `8058ef9`, and the same three runs were repeated. This is a
**fresh baseline, not a re-score**: the two affected transcripts from the guard runs were pruned, so
they could not be re-scored exactly. The post-scorer retention set keeps both.

| Metric | Before guard | After guard | Post-scorer |
|---|---|---|---|
| Should-pass range | 17–20/27 | 21–22/27 | **21–22/27** |
| Grounded | 62/62 | 98/98 | **56/56** |
| Controls | 4/8 | 6/8 | **6/8** |
| False abstentions | 3–5/16 | 0/16 | 0–1/16 |
| False answers | 1/9 | 2/9 | 2/9 |
| Cost | $0.079867 | $0.067453 | **$0.066449** |

Both targeted cases now pass all three runs: `anomaly-northgate-count` and
`anomaly-property-meters`. The range did not move because `unknown-meter` moved from passing to
failing in all three post-scorer runs and `anomaly-baseline` became flaky. The scorer gained no
model improvement; the real remaining failures are `elm-no-anomaly`, `elm-water`, `unknown-meter`,
`wrong-site-e1002` and `wrong-site-e1003`.

## What the evidence proves

- The replay harness and its 36 cases are stable: 27/27 should-pass and 9/9 controls behave as
  designed with no network.
- Tool results are captured from the gateway and validate against its output schemas; the seed
  contract catches drift.
- The live path works end to end: a real model calls the real read-only gateway, the REST oracle
  computes expected values independently, and the report records model, commit, tokens and cost.
- The live run exposes the failure modes above; it is evidence of behavior on one date and one
  model, not a quality ranking.
- Budget, gateway, model and tool failures keep a partial transcript and are scored.

## Not verified

- One live model and three three-run baselines: `gpt-4o-mini` at temperature 0, before 17–20/27,
  after guard 21–22/27 and post-scorer 21–22/27. This is not a model comparison or a stable quality
  score. The old run's 17/27 and its 15/27 re-score are historical, not part of these ranges.
- No judge model. Scoring is deterministic; a support/refusal judge is a later phase.
- The strict JSON envelope is intentional. Structured output makes numeric and prose answers unlikely
  on a supporting provider, but the parser still rejects them as contract failures.
- The live oracle reads REST at run time; the replay oracle still uses the committed seed snapshot.
- No retrieval, planning, approvals, durability, multi-agent or memory; those are phases 2–5.
- CI runs the non-database suite, the database tests against `postgres:16-alpine`, schema
  conformance, validation and the 36-case replay. CI does not run live, start the API, or regenerate
  the captured fixtures.
- `expected-fail-tool-error` is replay-only: live mode calls the real gateway and does not inject a
  tool error, so that control does not test live recovery.
