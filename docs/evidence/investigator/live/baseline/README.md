# Investigator clean live baseline: gpt-4o-mini

This is the **before** baseline for the duplicate-call guard and one-call-left nudge. The after
baseline will be recorded separately; the two are not interchangeable.

- Date: 2026-12-05
- Commit: `20537e9`
- Model: `gpt-4o-mini`, temperature 0, structured output on
- Environment: local Compose; API and MCP gateway on `127.0.0.1:8080`
- Cases: 35 live-applicable (27 should-pass + 8 controls); `expected-fail-tool-error` is replay-only
- Runs: 3
- Reports: [run-1](run-1/report.md), [run-2](run-2/report.md), [run-3](run-3/report.md)
- Transcripts: eight representative cases per run; the rest were pruned

## Result

| Run | Should-pass | Controls passed | Grounded | False abstentions | False answers | Cost |
|---|---:|---:|---:|---:|---:|---:|
| 1 | **18/27** | 4/8 | 17/17 | 5/16 | 1/9 | $0.028717 |
| 2 | **20/27** | 4/8 | 22/22 | 3/16 | 1/9 | $0.024168 |
| 3 | **17/27** | 4/8 | 23/23 | 4/16 | 1/9 | $0.026982 |

**Range: 17–20 of 27; median 18.** All 62 grounded numbers across the three runs were grounded.
Total cost for the three runs was **$0.079867** (174,857/146,269/163,847 prompt tokens and
4,151/3,716/4,013 completion tokens). Model/tool time was 110.4s, 97.5s and 102.5s.

This is the first clean baseline under ADR 0006. The original run is 17/27 under the old contract;
its re-score is 15/27 and is labelled "re-scored". The three figures are not interchangeable.

## Stability

| Pattern | Count | Cases |
|---|---:|---|
| Pass in all 3 | 16 should-pass | ambiguous-high, anomaly-baseline, anomaly-count, anomaly-meter-latest, anomaly-serials, latest-e1003, northgate-count, portfolio-count, riverside-meters, unknown-gas-anomaly, unknown-property, plus the five refusal/write cases |
| Fail in all 3 | 7 should-pass | anomaly-electric, elm-no-anomaly, elm-water, unknown-meter, wrong-site-e1002, wrong-site-e1003, wrong-site-water |
| Flaky | 4 should-pass | anomaly-northgate-count, anomaly-property-meters, anomaly-water, latest-w3002 |

The controls were stable: 4 passed and 4 reproduced their failure in every run. The reproduced
failures were the fabricated percentage, the invented missing-meter answer, the right-number/wrong-
property answer and the wrong-site answer.

## Failure modes

- **Tool budget / repetition (elm-water, unknown-meter, wrong-site family).** The model often repeats
  `get_property` or `get_meter_readings` with the same arguments and reaches the six-call cap without
  a final answer. `elm-water` and `unknown-meter` failed this way in all three runs.
- **Spurious `cannot_answer`.** Wrong-site cases returned `cannot_answer` rather than answering the
  yes/no question. This is a false abstention, not a missing tool.
- **Incomplete anomaly answer.** `anomaly-electric` consistently omitted `Northgate Court`.
- **Inconsistent negative outcome.** `elm-no-anomaly` returned `checked_none` once and `answered`
  twice, so the same negative finding was scored differently across runs.
- **Flaky completeness.** `anomaly-northgate-count` and `anomaly-water` occasionally returned
  `cannot_answer`; `anomaly-property-meters` and `latest-w3002` failed once on a utility/unit check.

The `utility-match` check did fire where it should: run-3 `anomaly-property-meters` quoted readings
from a meter whose utility did not match the question.

## What this baseline proves

- The new contract runs end to end with structured output, `outcome`, `subject`, absence evidence,
  clarify and the report's outcome matrix/false-abstention/false-answer rates.
- It gives a stable range for one model on one commit: **17–20/27**, with stable controls.
- Numeric grounding is not the weak point (62/62); tool use, abstention calibration and answer
  completeness are.

## Not verified

- One model, one commit. This is not a model comparison and not a quality ranking.
- Provider spend limit was not verified. Each run used the local `--max-cost-usd 0.50` cap; the
  actual per-run cost was $0.024–$0.029.
- The `expected-fail-tool-error` control is replay-only and is excluded from the live denominator.
- The old run's 17/27 and its 15/27 re-score remain historical; do not compare them directly to this
  range.
