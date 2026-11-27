# Phase 2 evidence: local end-to-end, accessibility and responsive checks

- Date: 2026-11-27
- Scope: Meter Watch local Compose stack (`http://localhost:5173`)
- Repository state: phase 2 complete, local `main`, not yet published to GitHub

## Environment

| Item | Version |
|---|---|
| OS | Windows, Docker Desktop (Linux containers) |
| Docker | 29.9.3 |
| PostgreSQL | 16.16 (container) |
| .NET SDK | 8.0.424 |
| Node.js | 24.16.0 |
| Playwright | 1.65.1 |
| Chromium | 159.0.8154.6 (Playwright headless shell) |
| axe-core | 4.14.1 via `@axe-core/playwright` |

## Commands

```bash
# API unit + integration tests (Testcontainers PostgreSQL 16)
dotnet test

# React unit tests
cd web && npm test

# End-to-end, accessibility and responsive checks
cd tests/e2e && npm test
```

The Playwright global setup runs `docker compose up -d --build --wait`, waits for
`/health/ready`, and deletes any manual readings left by a previous run. The write-flow spec
removes its own readings after each test, and global teardown resets the demo again.

## Results

| Suite | Result |
|---|---|
| API tests | 20 passed |
| React unit tests | 6 passed |
| Playwright, desktop Chromium | 10 passed |
| Playwright, 375px viewport | 10 passed |
| **Playwright total** | **20 passed in 17.0s** |

### Covered behaviour

- Portfolio loads with three properties, two seeded anomalies and the expected meter counts.
- Selecting a property swaps the meter panel and its cards.
- Readings expand newest first, twelve rows, and collapse again.
- Clicking an anomaly jumps to the owning property.
- A reading can be added through the real form; the card updates and a third anomaly appears.
- A duplicate period surfaces the API's `409` detail in the form without overwriting the reading.
- No horizontal overflow at 375px, on the console and with the write form open.
- Anomaly detail wraps instead of truncating at 375px.
- axe-core reports **no serious or critical violations** on the console or the open write form,
  in both desktop and mobile projects.

## Screenshots

![Desktop console](desktop-console.png)

![375px console](mobile-375-console.png)

Full-page captures also exist in `tests/e2e/test-results/` after each run, including the open write
form at 375px.

## Known limits

- Chromium only. Firefox and WebKit are not part of the local suite yet.
- No visual regression baselines; layout is asserted structurally and by viewport overflow.
- The suite depends on Docker and the Compose project name `meter-watch`.
- Writes are enabled locally by design. The read-only public path is covered by the API integration
  test that asserts `403`, not by a second deployed stack.
- CI is not wired yet. The workflow will run these same commands with OIDC and a disposable database
  in the Azure phase.
