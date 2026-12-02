# Phase 4 smoke evidence

- Timestamp: 2026-12-02T18:34:33Z
- Base URL: https://ca-mw-demo-dzuqdq-web.kindmoss-beeff85f.uksouth.azurecontainerapps.io
- Resource group: rg-meter-watch-demo
- Checks: 16 passed, 0 failed

| Check | Result | Detail |
|---|---|---|
| Public URL uses HTTPS | PASS | https://ca-mw-demo-dzuqdq-web.kindmoss-beeff85f.uksouth.azurecontainerapps.io |
| Web root returns 200 | PASS | HTTP 200 |
| Web root serves Meter Watch | PASS | title present |
| Liveness healthy | PASS | HTTP 200, status=Healthy |
| Readiness healthy | PASS | HTTP 200, status=Healthy |
| Writes disabled | PASS | writesEnabled=False |
| Three properties | PASS | count=3 |
| Two seeded anomalies | PASS | count=2, serials=E-1001, W-3002 |
| Direct write returns 403 | PASS | HTTP 403 |
| Web app is public | PASS | count=1 |
| API ingress is internal | PASS | count=1 |
| PostgreSQL public access disabled | PASS | publicNetworkAccess=Disabled |
| Private endpoint present | PASS | count=1 |
| ACR admin disabled | PASS | adminUserEnabled=False |
| Key Vault RBAC enabled | PASS | enableRbacAuthorization=True |
| Resource group populated | PASS | count=15 |

Cost and budget are reviewed in Cost Management; see the phase 4 evidence template.