# Investigator baseline: duplicate-call guard (after)

- Date: 2026-12-05
- Commit: `7fddaaf`
- Model: `gpt-4o-mini`, temperature 0, structured output on
- Cases: 35 live-applicable (27 should-pass + 8 controls)
- Runs: 3
- Reports: [run-1](run-1/report.md), [run-2](run-2/report.md), [run-3](run-3/report.md)
- Transcripts: eight representative cases per run; the rest were pruned

This is the **after** for the duplicate-call guard and one-call-left nudge. The before is
[../baseline/README.md](../baseline/README.md). The two ranges are not interchangeable with the old
17/27 run or its 15/27 re-score.

## Before and after

| Metric | Before (`20537e9`) | After (`7fddaaf`) |
|---|---|---|
| Runs | 18, 20, 17 / 27 | **21, 22, 22 / 27** |
| Range | 17–20 | **21–22** |
| Median | 18 | **22** |
| Grounded numbers | 62/62 | **98/98** |
| Controls | 4/8 passed | **6/8 passed** |
| False abstentions | 3–5/16 | **0/16** |
| False answers | 1/9 | 2/9 |
| Duplicate calls | not recorded | 10 / 8 / 8 |
| Cost | $0.079867 | **$0.067453** |

After-run detail:

| Run | Should-pass | Controls | Grounded | Tokens (prompt/completion) | Time | Cost |
|---|---:|---:|---:|---:|---:|---:|
| 1 | **21/27** | 6/8 | 32/32 | 141,681 / 3,832 | 95.7s | $0.023552 |
| 2 | **22/27** | 6/8 | 22/22 | 132,115 / 3,614 | 93.4s | $0.021985 |
| 3 | **22/27** | 6/8 | 44/44 | 131,318 / 3,698 | 91.4s | $0.021916 |

## Stability after

- **21 should-pass cases passed all three runs.**
- **5 should-pass cases failed all three:** `anomaly-northgate-count`, `elm-no-anomaly`,
  `elm-water`, `wrong-site-e1002`, `wrong-site-e1003`.
- **1 flaky:** `anomaly-property-meters`.
- Controls: the fabricated percentage and invented missing-meter controls now pass; the
  right-number/wrong-property and wrong-site controls still reproduce their failures.

The guard removed the false-abstention spike: `unknown-meter`, `wrong-site-water` and
`anomaly-electric` now pass, and no should-pass case ends in a spurious `cannot_answer`. The model
still uses 8–10 duplicate calls, but the guard message is visible and the cases finish inside the
budget.

## Remaining failures

- **`elm-no-anomaly`** — returns `answered` instead of `checked_none`; the negative finding is
  scored as a false answer.
- **`elm-water`** — returns an answer (sometimes with gas readings) instead of `not_found`; the
  utility check fires in two runs.
- **`wrong-site-e1002` / `wrong-site-e1003`** — answers “no” but does not name the meter's actual
  property.
- **`anomaly-northgate-count`** — the answer says “one electricity meter”; the `mentions: 1` check
  only matches the digit, so this is a **scorer precision issue**, not a wrong answer.
- **`anomaly-property-meters`** — one run failed `utility-match` on a question that asks for meters,
  not readings. The check should skip non-reading questions; also a scorer precision issue.

The first four are contract/answer-selection behaviour. The last two are follow-up scorer fixes and
should not be used to judge the model.

## Not verified

- One model, one commit, three runs. Not a model comparison or a quality ranking.
- Provider spend limit is still not verified; each run used the local `$0.50` cap.
- The old 17/27 and its 15/27 re-score are historical and not comparable to this range.
