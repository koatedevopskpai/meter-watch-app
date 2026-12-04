# Web component review follow-up

- Date: 2026-12-04
- Scope: `web/src` (app shell, API client, formatters, components), `web/nginx.conf.template`,
  `vite.config.ts`, the build and the unit tests
- Status: the missing browser security headers are fixed and deployed in `bd13b53`; the remaining
  findings are open

## Findings

| # | Finding | Disposition |
|---|---|---|
| 1 | The nginx web tier sent no browser security headers: no CSP, `nosniff`, framing, referrer or HSTS policy | **Fixed.** Server-scope CSP plus `X-Content-Type-Options`, `X-Frame-Options`, `Referrer-Policy`, `Permissions-Policy` and HSTS, all with `always`; `server_tokens off`. Pinned by `web/src/nginx.test.ts`, `tests/e2e/tests/security-headers.spec.ts` and two live verifier checks. |
| 2 | The UI hard-codes the 20% anomaly threshold while the API threshold is configurable | **Open.** `AnomalyPanel` and `MeterCard` state 20%; changing `Anomaly:ThresholdPercent` makes the copy wrong. The API config should carry the threshold to the client. |
| 3 | The meter card and the anomaly list use different rules | **Open.** `MeterCard` highlights a reading more than 20% above the previous reading; the anomaly rule is 20% above the three-period average. A card can be red without being an anomaly, or the reverse. |
| 4 | The confirm screen shows form input, not the signed values | **Open.** The preview response does not echo the value and date, so the UI displays `Number(value)` and the form date. The server limits now reject values that cannot be stored, so they should agree, but echoing the signed values would make the binding visible. |
| 5 | Smaller items | **Open.** `new Date().toISOString()` gives a UTC "today" limit; `/api/config` shares one `Promise.all` with properties and anomalies, so its failure empties the overview; API errors render as `Request failed with status N` and do not explain `429`; chat tool calls key on `name-durationMs`; the client `Number(value) > 0` check allows values below the 0.001 minimum and relies on the server. |
| 6 | Thin unit coverage | **Partly addressed.** The suite is now 10 tests: the formatters, the anomaly panel and the nginx header template. `AddReadingForm`, `McpExplorer`, `MeterCard` and `App` are still covered only by Playwright. |

## What is solid

- No script-injection sinks. There is no `dangerouslySetInnerHTML` or `innerHTML` anywhere in
  `web/src`; model text, tool results, server errors and property names render as React text.
- No secrets in the bundle. nginx injects the write key; the browser never holds it, and the client
  only calls same-origin `/api/*` paths.
- The write UI keeps the preview -> confirm flow, disables the confirm button while saving, and only
  renders when `writesEnabled` is true. The Explorer's token button only fills the arguments box.
- Accessibility basics: semantic landmarks, `aria-current`/`aria-expanded`, table captions,
  `role="alert"`/`aria-live` regions and a labelled chat input, plus an axe-core e2e check.
- Effects use cancellation flags, so late responses do not update unmounted views.
- Strict TypeScript with `noUnusedLocals`, a small runtime dependency list and a lockfile used by
  `npm ci`.

## Verification

- `npm run build`: `tsc --noEmit` and the Vite production build pass; 164 kB (52 kB gzipped).
- `npm test`: 10 tests in 3 files.
- `tests/e2e` against the Compose stack (nginx, CSP active): 32 passed, 4 skipped.
- Live demo `bd13b53`: 28 passed, 4 skipped; zero console errors under the CSP; the verifier is
  25/25 including the header checks.
- Local container check: the headers were present on a `200` from `/` and on a `502` from a dead
  `/api` upstream.

## Not verified

- Trivy, CodeQL, Gitleaks and the Docker builds were not re-run locally; they run in CI, which is
  green on `bd13b53`.
- `styles.css` was read but not audited rule by rule.

## Test count note

An external review reported "6 web tests in two files". That run predates `bd13b53`, which added
`web/src/nginx.test.ts` with four header tests. On current `main`, `cd web && npm test` reports
**10 tests in 3 files**; the docs and this review use that number.
