# Web component review follow-up

- Date: 2026-12-04
- Scope: `web/src` (app shell, API client, formatters, components), `web/nginx.conf.template`,
  `vite.config.ts`, the build and the unit tests
- Status: the browser headers, threshold, card rule, confirm-screen echo and unit coverage are fixed;
  the small UX items remain open
- Fixed in: `bd13b53` (headers), `9dde139` (threshold, card rule), `6cc4541` (confirm-screen echo)

## Findings

| # | Finding | Disposition |
|---|---|---|
| 1 | The nginx web tier sent no browser security headers: no CSP, `nosniff`, framing, referrer or HSTS policy | **Fixed.** Server-scope CSP plus `X-Content-Type-Options`, `X-Frame-Options`, `Referrer-Policy`, `Permissions-Policy` and HSTS, all with `always`; `server_tokens off`. Pinned by `web/src/nginx.test.ts`, `tests/e2e/tests/security-headers.spec.ts` and two live verifier checks. |
| 2 | The UI hard-codes the 20% anomaly threshold while the API threshold is configurable | **Fixed.** `/api/config` publishes `anomalyThresholdPercent`; `AnomalyPanel` renders it instead of a literal. |
| 3 | The meter card and the anomaly list use different rules | **Fixed.** `MeterCard` no longer compares the latest reading with the previous one. It highlights only when the meter appears in `/api/anomalies`, so the card and the list cannot disagree. |
| 4 | The confirm screen shows form input, not the signed values | **Fixed.** The preview response echoes `readingDate` and `value` from the same proposal that is signed; the confirm screen renders those. `Preview_echoes_the_values_the_token_binds` compares the response with `TryRead` on the token, and the form test feeds a different preview value to prove the screen follows the server. |
| 5 | Smaller items | **Open.** `new Date().toISOString()` gives a UTC "today" limit; `/api/config` shares one `Promise.all` with properties and anomalies, so its failure empties the overview; API errors render as `Request failed with status N` and do not explain `429`; chat tool calls key on `name-durationMs`; the client `Number(value) > 0` check allows values below the 0.001 minimum and relies on the server. |
| 6 | Thin unit coverage | **Fixed.** 22 tests in 6 files, including `AddReadingForm`, `McpExplorer`, `MeterCard` and the threshold variants of `AnomalyPanel`. `App` is still covered by Playwright rather than a unit test. |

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
- `npm test`: 24 tests in 6 files, including the threshold variants, the card rule, the write form
  and the Explorer.
- `tests/e2e` against the Compose stack (nginx, CSP active): 32 passed, 4 skipped.
- Live demo `6cc4541`: 28 passed, 4 skipped; zero console errors under the CSP; the verifier is
  26/26 including the header and threshold checks.
- Local container check: the headers were present on a `200` from `/` and on a `502` from a dead
  `/api` upstream.
- `nginx.test.ts` also asserts that no `location` block adds its own `add_header`. nginx drops the
  server-level set in a location that defines one, so this keeps future changes from silently
  removing the headers.
- The Compose/demo console check reads `/api/config` and asserts the rendered threshold matches it,
  so the UI copy cannot drift from the API setting.

## Not verified

- Trivy, CodeQL, Gitleaks and the Docker builds were not re-run locally; they run in CI, which is
  green on `6cc4541`.
- `styles.css` was read but not audited rule by rule.

## Test count note

An external review reported "6 web tests in two files". That run predates `bd13b53`, which added
`web/src/nginx.test.ts` with four header tests. The count is now 24 tests in 6 files after the
threshold/card/component-test change; the docs and this review use that number.
