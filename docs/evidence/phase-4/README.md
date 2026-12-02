# Phase 4 evidence

Fill this in during the demo window. Keep it factual; the verifier output is the source of truth.

## Window

| Item | Value |
|---|---|
| Start (UTC) | |
| Teardown (UTC) | |
| Public URL | |
| Deployed commit | |
| Image tag | |
| ACR | |
| Deploy method | GitHub Actions / local script |

## Smoke verification

Paste or link the latest `smoke-*.md` report.

| Check | Result |
|---|---|
| Web root 200 over HTTPS | |
| `/health/live` healthy | |
| `/health/ready` healthy | |
| `/api/config` writes disabled | |
| Three properties, two anomalies | |
| Direct write returns 403 | |
| API ingress internal only | |
| PostgreSQL public access disabled | |
| Private endpoint present | |
| ACR admin disabled | |
| Key Vault RBAC enabled | |

## Browser checks

| Check | Result |
|---|---|
| Desktop console renders | |
| 375px without horizontal overflow | |
| axe serious/critical violations | |
| Read-only badge visible | |
| No "Add reading" control | |

## Infrastructure proof

```text
terraform output web_url
terraform output api_internal_fqdn
terraform output postgres_fqdn
az postgres flexible-server list -g rg-meter-watch-demo --query "[0].network.publicNetworkAccess"
az network private-endpoint list -g rg-meter-watch-demo --query "length(@)"
```

## Cost

| Item | Estimate | Actual |
|---|---|---|
| Container Apps | $1–2 | |
| PostgreSQL B1ms + storage (48 h) | ~$1.20 | |
| Private endpoint + DNS (48 h) | ~$0.60 | |
| ACR Basic (prorated) | ~$0.35 | |
| Key Vault, logs, App Insights | $0.50–1 | |
| **Total** | **~$4–6** | |

## Teardown

| Check | Result |
|---|---|
| Scheduled teardown timestamp | |
| Resource group deleted | |
| No demo resources remain | |
| Automation account and schedule removed | |
| Key Vault purged or intentionally retained | |
| State storage retained | |
| Final cost recorded | |

## Notes

- What went wrong and how it was fixed.
- Anything a reviewer should know about the deployment.
