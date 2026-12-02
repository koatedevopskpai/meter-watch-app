# Phase 4 evidence

- Status: demo torn down on 2026-12-02 for the phase 5 rebuild; scheduled teardown path validated
- Window: 2026-12-02T16:56Z to 2026-12-02T19:51Z (early manual teardown)
- Verifier report: [smoke-20261202-183433.md](smoke-20261202-183433.md)

## Window

| Item | Value |
|---|---|
| Start (UTC) | 2026-12-02T18:30:21Z (final deploy; first live 2026-12-02T16:56Z) |
| Teardown (UTC) | 2026-12-02T19:51:51Z (manual destroy, early for the phase 5 rebuild) |
| Scheduled teardown (original) | 2026-12-04T18:30:21Z |
| Public URL | https://ca-mw-demo-dzuqdq-web.kindmoss-beeff85f.uksouth.azurecontainerapps.io (now offline) |
| Deployed commit | `c9268c29534465ff3e0a9172042a84d35a0fe11f` |
| Image tag | `c9268c29534465ff3e0a9172042a84d35a0fe11f` |
| ACR | `acrmeterwatchdzuqdq` |
| Deploy method | GitHub Actions run [46940154105](https://github.com/koatedevopskpai/meter-watch-app/actions/runs/46940154105) |
| Destroy method | GitHub Actions run [46951812979](https://github.com/koatedevopskpai/meter-watch-app/actions/runs/46951812979) |

## Smoke verification

All 16 checks in the verifier report pass. The report is the source of truth; the table summarises it.

| Check | Result |
|---|---|
| Web root 200 over HTTPS | PASS |
| `/health/live` healthy | PASS |
| `/health/ready` healthy | PASS |
| `/api/config` writes disabled | PASS |
| Three properties, two anomalies | PASS |
| Direct write returns 403 | PASS |
| API ingress internal only | PASS |
| PostgreSQL public access disabled | PASS |
| Private endpoint present | PASS |
| ACR admin disabled | PASS |
| Key Vault RBAC enabled | PASS |
| Resource group populated (15 resources) | PASS |

## Browser checks

The live read-only suite ran against the stable URL with `npm run test:demo`:

```text
16 passed, 4 skipped
```

The four skipped checks are the write-form accessibility and responsive checks. They skip
themselves when `/api/config` reports `writesEnabled: false`.

| Check | Result |
|---|---|
| Desktop console renders | PASS |
| 375px without horizontal overflow | PASS |
| axe serious/critical violations | PASS |
| Read-only badge visible | PASS |
| No "Add reading" control | PASS |
| Write form checks | SKIPPED (writes disabled) |

Screenshots: [desktop-1440.png](desktop-1440.png), [mobile-375.png](mobile-375.png).

## Infrastructure proof

```text
web_url          = https://ca-mw-demo-dzuqdq-web.kindmoss-beeff85f.uksouth.azurecontainerapps.io
api_internal_fqdn = ca-mw-demo-dzuqdq-api.internal.kindmoss-beeff85f.uksouth.azurecontainerapps.io
postgres_fqdn    = psql-mw-demo-dzuqdq.postgres.database.azure.com
public network   = Disabled
private endpoints = 1
```

The API container app has external ingress disabled. The web app is the only public entry point and
proxies `/api` and `/health` to the API's internal FQDN.

## Cost

| Item | Estimate | Actual |
|---|---|---|
| Container Apps | $1–2 | Pending |
| PostgreSQL B1ms + storage (48 h) | ~$1.20 | Pending |
| Private endpoint + DNS (48 h) | ~$0.60 | Pending |
| ACR Basic (prorated) | ~$0.35 | Pending |
| Key Vault, logs, App Insights | $0.50–1 | Pending |
| **Total** | **~$4–6** | Pending |

Azure Cost Management lags by up to a day. The budget is $20 with alerts at 80% and 100%.

## Teardown

| Check | Result |
|---|---|
| Scheduled teardown timestamp | 2026-12-04T18:30:21Z (schedule next run 18:30Z) |
| Teardown account identity scope | Contributor on `rg-meter-watch-demo` only |
| Scheduled path tested against a throwaway group | PASS — one-time schedule fired at 2026-12-02T18:40Z, job Completed, test group deleted |
| Resource group deleted | PASS — manual destroy completed 2026-12-02T19:51Z |
| No demo resources remain | PASS — `az group exists` false |
| Automation account and schedule removed | PASS — no Automation accounts in the state group |
| Key Vault purged or intentionally retained | PASS — soft-deleted vault purged by Terraform |
| State storage retained | Yes, by design |
| Final cost recorded | Pending Cost Management data |

The production schedule did not fire because the demo was torn down early for the phase 5 rebuild.
The scheduled path was validated separately against a throwaway group, and the new deployment
re-arms a fresh 48-hour schedule. The early destroy used the `destroy` workflow, which also removed
the Automation account and purged the vault.

## Notes

- The first full apply exposed three provider-level issues that the plan could not catch:
  Container Apps needs `logs_destination = "log-analytics"`; PostgreSQL's server-assigned zone must
  be ignored; and the implicit Consumption workload profile must be ignored. All three are fixed.
- The web proxy originally used the short Container Apps name and forwarded the public Host header.
  It now uses the stable internal API FQDN and passes the upstream Host, so revisions do not break
  the proxy.
- `web_url` now uses the app-level ingress FQDN, not the revision FQDN, so the public link survives
  redeploys.
- The verifier now parses Azure JSON arrays before counting; two JMESPath `length(@)` queries were
  mangled by `cmd.exe` on Windows.
- The teardown runbook uses the Automation sandbox MSI endpoint with the full ARM audience and
  treats a post-delete 403 as completion, because the identity's only role is scoped to the group
  being deleted.
