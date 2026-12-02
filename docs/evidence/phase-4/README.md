# Phase 4 evidence

- Status: demo live, scheduled teardown armed
- Window: 48 hours
- Verifier report: [smoke-20261202-183433.md](smoke-20261202-183433.md)

## Window

| Item | Value |
|---|---|
| Start (UTC) | 2026-12-02T18:30:21Z (final deploy; first live 2026-12-02T16:56Z) |
| Teardown (UTC) | 2026-12-04T18:30:21Z |
| Public URL | https://ca-mw-demo-dzuqdq-web.kindmoss-beeff85f.uksouth.azurecontainerapps.io |
| Deployed commit | `c9268c29534465ff3e0a9172042a84d35a0fe11f` |
| Image tag | `c9268c29534465ff3e0a9172042a84d35a0fe11f` |
| ACR | `acrmeterwatchdzuqdq` |
| Deploy method | GitHub Actions run [46940154105](https://github.com/koatedevopskpai/meter-watch-app/actions/runs/46940154105) |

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
| Resource group deleted | Pending the scheduled run |
| No demo resources remain | Pending |
| Automation account and schedule removed | Pending final destroy |
| Key Vault purged or intentionally retained | Pending |
| State storage retained | Yes, by design |
| Final cost recorded | Pending |

The scheduled-path test used a second one-time schedule linked to the same runbook with a throwaway
resource group. The job authenticated with the Automation identity, deleted the group and reported
`teardown complete`; the production schedule was not touched. After the production teardown fires,
run the `destroy` workflow once to clear Terraform state and remove the Automation account.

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
