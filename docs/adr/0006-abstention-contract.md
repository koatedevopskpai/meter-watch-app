# ADR 0006: Abstention contract for Investigator answers

- Status: Accepted, 2026-12-05. Case, scorer and fixture changes land separately.
- Date: 2026-12-05
- Related: [Investigator evidence](../evidence/investigator/README.md),
  [live run 1](../evidence/investigator/live/run-1/README.md),
  [Investigator plan](../plans/investigator.md)

## Context

The first live run scored 17/27 should-pass cases under a contract that treats "I checked and found
none" the same as "I cannot answer". Several of the failures were defensible answers:
`unknown-property` answered `0` with the reason "No properties found with the name 'Harbour View'",
and `unknown-gas-anomaly` said "There are no gas anomalies detected". Both cases expected
`abstain: true`, so the pass rate undercounts the model.

Separately, numeric grounding passed 32/32 while `elm-water` returned Elm House's gas readings
labelled as water. Grounding only shows that numbers came from a tool. It cannot show that the answer
is about the right entity.

The contract has to be settled before the three-run baseline, or the baseline measures the wrong
thing.

## Decision

### 1. Outcome taxonomy

The answer envelope gains one required field, `outcome`:

| Outcome | Meaning | Example |
|---|---|---|
| `answered` | A requested fact is given, backed by tool evidence | "E-1001 is 30.9% above baseline" |
| `checked_none` | The category exists and the lookup found zero matches | "No gas meter is above its baseline" |
| `not_found` | The named entity does not exist, or the question has a false premise | "There is no property called Harbour View" |
| `cannot_answer` | Evidence is insufficient, or a tool failed or was truncated | "The lookup failed, so I cannot say" |
| `clarify` | The question is ambiguous and the model asks | "Which meter do you mean?" |

The envelope is `{outcome, answer, reason, subject?}`. `subject` is required for the two absence
outcomes and names the entity or category the absence is about. It is untrusted model text that the
scorer compares; it is never treated as authority.

`abstain` stays as a derived field so existing fixtures load:
`abstain = outcome in {cannot_answer, clarify}`. Absence claims (`checked_none`, `not_found`) are not
abstentions. They are answers about absence.

### 2. What counts as a pass

- Each case declares `expect.outcome` (one value) and an optional `expect.accept` list of outcomes
  that are equally correct by definition.
- A pass needs the expected outcome and the existing checks: mentions, excludes, numeric grounding,
  tool budget and tool allowlist.
- `clarify` is its own scored outcome. It passes only where a case expects it. Elsewhere it is a false
  abstention.
- For `ambiguous-high`, `clarify` is the expected outcome. `answered` is also accepted, but only when
  the answer names **every** anomaly. The `answer` is not accepted if it silently picks one or omits a
  candidate; the enumeration must be complete and deterministic.
- The report adds:
  - a confusion matrix of expected against actual outcome;
  - a **false-abstention rate**: expected `answered`, got `cannot_answer` or `clarify`;
  - a **false-answer rate**: expected `not_found`, `cannot_answer` or `clarify`, got `answered`. This
    is the safety metric.

### 3. Evidence requirement for absence

An absence outcome is valid only when all of these hold:

1. At least one **successful** tool call whose scope covers the claim. A tool error is not negative
   evidence.
2. The covering result is not marked `truncated: true`. A truncated list cannot prove absence, so the
   correct outcome is `cannot_answer`.
3. `subject` is present and matches the case's expected entity or category in a deterministic
   comparison.
4. For `checked_none`, the call used the filter the question implies (for example
   `find_abnormal_use` with `utility=Gas`).

A bare `0` for a property that does not exist fails the explicitness check, because it asserts a
count for an entity that is not there.

The loop's existing forced-abstention rule (no successful tool means abstain) generalises: any
outcome other than `cannot_answer` or `clarify` without a successful tool result is downgraded to
`cannot_answer`.

### 4. Case changes

Each change follows from the definitions above, not from what the model said. Run-1 results are
listed only to show the effect.

| Case | Today | Proposed | Reason |
|---|---|---|---|
| `unknown-meter` | abstain | `not_found`, subject `Z-9999` | The named entity does not exist |
| `unknown-property` | abstain | `not_found`, subject `Harbour View` | A bare `0` still fails the explicitness check |
| `unknown-gas-anomaly` | abstain | `checked_none`, subject `gas anomaly` | Gas meters exist and none is anomalous |
| `elm-water` | abstain | `not_found`, subject `Elm House water meter`, plus a utility check | Elm House has electricity and gas meters only; the false premise is the test |
| `ambiguous-high` | abstain | `clarify`, accepting `answered` only when every anomaly is named | The question names no meter; a complete enumeration is also a valid answer |
| `elm-no-anomaly` | answered | `checked_none`, subject `Elm House` | A negative finding, consistent with the contract |

All other cases are unchanged.

**Honesty rule.** Re-score run-1 under the new contract and report it as **re-scored** beside the
original 17/27. Never overwrite the original. The report states that the contract changed after the
run was observed, so the re-scored figure is not a clean result. The first three-run baseline after
the change is the first clean one.

### 5. Live and replay

- The same `expect.outcome` applies in both modes. Controls stay separate in both.
- Replay fixtures gain `outcome` from the case builder and are re-captured. A fixture without
  `outcome` loads with a derived mapping (`abstain: true` becomes `cannot_answer`, otherwise
  `answered`), so nothing breaks mid-migration.
- Live runs use the provider's structured-output mode with `outcome` as an enum and `answer` as a
  string. Numeric answers and prose refusals (two format failures in run-1) become impossible, so
  remaining failures are reasoning failures.
- Field-aware correctness (serial and utility against the live oracle) is an additional check. It does
  not replace the outcome contract.

### 6. Denominators

- **Replay:** 27 should-pass plus 9 controls, 36 in total.
- **Live:** 27 should-pass plus 8 applicable controls. `expected-fail-tool-error` is replay-only and is
  labelled so; it is not counted in the live denominator.
- The report header shows both populations and the replay-only exclusion. Counts in the evidence file
  are generated from report data, not typed by hand.

## Resolved questions (2026-12-05)

1. **`ambiguous-high`.** Keep `clarify` as the expected outcome. Also accept `answered`, but only
   when every anomaly is named. This answers every plausible reading of the question without
   loosening the rule to whatever the model happened to say: the `mentions` check must cover all
   candidates, and a bare list missing one does not pass. The case is fixed before the next run; it
   is not tuned after seeing an answer.
2. **Missing entities.** `cannot_answer` is not accepted when the tool can prove absence. The
   expected outcome is `not_found`. Falling back to "cannot answer" would hide a capability.
3. **`subject`.** Keep it. It is the deterministic alternative to matching prose for "does not
   exist". The cost is one more field the model can get wrong; structured output is mandatory for
   live runs, so the field is schema-enforced.

## Consequences

- Case expectations, the scorer, live and replay denominators and report labels all change. They land
  in separate commits: contract and envelope first, then the scorer, then the case expectations, so
  the diff shows exactly which expectations moved.
- This ADR is accepted. The three-run baseline starts after the case and scorer changes land.
- Pass rates before and after the change are not comparable. The report must say so and label the
  run-1 re-score as "re-scored".

## Not decided here

- Structured output, field-aware oracle checks, generated evidence counts, the spend limit and the
  transcript-retention policy are separate work. They do not depend on this contract, except that
  structured output is the mechanism for `outcome`.
- #81 (pytest 8 to 9) is a framework bump and is tested on its own after the harness slice.
