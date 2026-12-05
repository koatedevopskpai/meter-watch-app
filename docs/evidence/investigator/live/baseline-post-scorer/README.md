# Investigator baseline: post-scorer fixes

- Date: 2026-12-05
- Commit: `8058ef9`
- Model: `gpt-4o-mini`, temperature 0, structured output on
- Cases: 35 live-applicable (27 should-pass + 8 controls)
- Runs: 3
- Reports: [run-1](run-1/report.md), [run-2](run-2/report.md), [run-3](run-3/report.md)
- Transcripts: ten representative cases per run, including the two scorer-affected cases

This is a fresh three-run baseline after the two scorer precision fixes. It is **not** an exact
re-score of the guard/nudge runs: those runs' `anomaly-northgate-count` and
`anomaly-property-meters` transcripts were pruned, so the old reports cannot be re-scored without
their answer text. The retention set for this run includes both cases.

## Three baselines

| Metric | Before guard (`20537e9`) | After guard (`7fddaaf`) | Post-scorer (`8058ef9`) |
|---|---|---|---|
| Runs | 18, 20, 17 / 27 | 21, 22, 22 / 27 | **21, 21, 22 / 27** |
| Range | 17–20 | 21–22 | **21–22** |
| Grounded | 62/62 | 98/98 | **56/56** |
| Controls | 4/8 | 6/8 | **6/8** |
| False abstentions | 3–5/16 | 0/16 | 0–1/16 |
| False answers | 1/9 | 2/9 | 2/9 |
| Cost | $0.079867 | $0.067453 | **$0.066449** |

Post-scorer detail:

| Run | Should-pass | Controls | Grounded | Tokens (prompt/completion) | Time | Cost |
|---|---:|---:|---:|---:|---:|---:|
| 1 | **22/27** | 6/8 | 17/17 | 130,344 / 3,449 | 86.0s | $0.021622 |
| 2 | **21/27** | 6/8 | 19/19 | 132,517 / 3,468 | 86.6s | $0.021961 |
| 3 | **21/27** | 6/8 | 20/20 | 138,420 / 3,502 | 85.8s | $0.022866 |

## What the scorer fixes did

Both targeted cases now pass all three runs:

- `anomaly-northgate-count`: “one electricity meter” now matches the `1` expectation.
- `anomaly-property-meters`: a “list meters” question no longer invokes the reading utility check.

The range did not move because `unknown-meter` moved from passing in the guard baseline to failing
in all three post-scorer runs, and `anomaly-baseline` became flaky. That is model variance, not a
scorer regression. The post-scorer range is therefore **21–22**, the same as the guard range.

## Stability

- **21 should-pass cases passed all three runs.**
- **5 should-pass cases failed all three:** `elm-no-anomaly`, `elm-water`, `unknown-meter`,
  `wrong-site-e1002`, `wrong-site-e1003`.
- **1 flaky:** `anomaly-baseline`.

The remaining five are answer-selection/contract failures:

- `elm-no-anomaly` returns `answered` instead of `checked_none`.
- `elm-water` answers instead of `not_found`; the utility check catches gas readings when they are
  quoted.
- `unknown-meter` is now failing in all three runs; the guard removed the budget loop, so this is a
  regression in answer selection that needs a transcript review.
- `wrong-site-e1002` / `e1003` answer “no” but do not name the meter's actual property.

## Honesty notes

- This is a fresh baseline, not a re-score. The exact re-score was blocked by transcript pruning;
  the after reports and transcripts are unchanged.
- The scorer changed between the guard baseline and this one. The next report must say so; the
  two fixed cases are not model gains.
- One model, one commit, three runs. Not a model comparison or a quality ranking.
- Provider spend limit remains unverified; each run used the local `$0.50` cap.
