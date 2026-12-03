# Azure 48-hour demo: evidence captured before teardown

- Captured: 2026-12-02T19:25:12Z
- Public URL: https://ca-mw-demo-dzuqdq-web.kindmoss-beeff85f.uksouth.azurecontainerapps.io
- Deployed commit: `c9268c29534465ff3e0a9172042a84d35a0fe11f`
- Deploy run: https://github.com/koatedevopskpai/meter-watch-app/actions/runs/46940154105
- Subscription: `<subscription-id>`
- Resource group: `rg-meter-watch-demo` (`uksouth`)
- Tags: `project=meter-watch`, `environment=demo`, `managed_by=terraform`, `owner=koate`

Data hygiene: meter, property and reading IDs in this evidence are synthetic seed data. Real
subscription, resource and network identifiers are redacted. No keys, connection strings or model
credentials are recorded.

## Resources at capture time

| Name | Type |
|---|---|
| `acrmeterwatchdzuqdq` | `Microsoft.ContainerRegistry/registries` |
| `appi-mw-demo-dzuqdq` | `Microsoft.Insights/components` |
| `cae-mw-demo-dzuqdq` | `Microsoft.App/managedEnvironments` |
| `caj-mw-demo-dzuqdq-bootstrap` | `Microsoft.App/jobs` |
| `ca-mw-demo-dzuqdq-api` | `Microsoft.App/containerApps` |
| `ca-mw-demo-dzuqdq-web` | `Microsoft.App/containerApps` |
| `id-mw-demo-dzuqdq` | `Microsoft.ManagedIdentity/userAssignedIdentities` |
| `kv-mw-demo-dzuqdq` | `Microsoft.KeyVault/vaults` |
| `log-mw-demo-dzuqdq` | `Microsoft.OperationalInsights/workspaces` |
| `pe-mw-demo-dzuqdq-postgres` | `Microsoft.Network/privateEndpoints` |
| `pe-mw-demo-dzuqdq-postgres.nic.<nic-guid-redacted>` | `Microsoft.Network/networkInterfaces` |
| `privatelink.postgres.database.azure.com` | `Microsoft.Network/privateDnsZones` |
| `privatelink.postgres.database.azure.com/link-mw-demo-dzuqdq-postgres` | `Microsoft.Network/privateDnsZones/virtualNetworkLinks` |
| `psql-mw-demo-dzuqdq` | `Microsoft.DBforPostgreSQL/flexibleServers` |
| `vnet-mw-demo-dzuqdq` | `Microsoft.Network/virtualNetworks` |

## Verification

- Smoke verifier: 16/16 PASS (see `smoke-report.md`)
- Live browser suite: 16 passed, 4 skipped (write-form checks skip when writes are disabled)
- `/api/config`: `{"writesEnabled":false,"environment":"Production"}`
- Direct write: HTTP 403

## Teardown design

- Automation account: `aa-mw-demo-dzuqdq` in `rg-meter-watch-tfstate`
- Runbook: `teardown-demo` (PowerShell, system-assigned identity)
- Schedule: `teardown-once`
- Next run: `2026-12-04T18:30:00+00:00`
- Time zone: `Etc/UTC`
- Identity scope: `Contributor` on `rg-meter-watch-demo` only
- The runbook posts to the Automation sandbox MSI endpoint with the full ARM audience, deletes the
  resource group, polls until ARM returns 403/404 (the group-scoped role disappears with the group),
  and reports completion.

## Scheduled-path test

A second one-time schedule linked the same runbook to `rg-mw-teardown-test`. The schedule fired at
2026-12-02T18:40Z; the job completed and the test group was deleted. The production schedule was not
touched.

- [Output] Teardown starting for resource group 'rg-mw-teardown-test' at 2026-12-02T18:40:36.9123679+00:00.
- [Output] Identity endpoint: http://localhost/metadata/identity/oauth2/token
- [Output] Requesting an Azure Resource Manager token.
- [Output] Token acquired.
- [Output] Delete URI: [https://management.azure.com/subscriptions/&lt;subscription-id-redacted&gt;/resourcegroups/rg-mw-teardown-test?api-version=2021-04-01]
- [Output] Delete request accepted for 'rg-mw-teardown-test'.
- [Output] Resource group 'rg-mw-teardown-test' is no longer visible (HTTP 404); teardown complete.

## Budget

- Budget: `budget-mw-demo-dzuqdq`, amount `20.0`, monthly grain
- Estimate for 48 hours: ~–6
- Actual Cost Management figures lag by up to a day

## What the first real deploy exposed

1. Container Apps environment needs `logs_destination = "log-analytics"` when a Log Analytics
   workspace is attached.
2. PostgreSQL Flexible Server's server-assigned `zone` must be ignored; clearing it is rejected
   unless the standby zone is swapped.
3. The Container Apps environment returns an implicit `Consumption` workload profile; it must be
   ignored to avoid a no-op update that fails.
4. `web_url` must use the app-level ingress FQDN, not the revision FQDN, or the public link breaks
   on the next revision.
5. The web proxy must use the API's full internal FQDN and forward the upstream Host; the short app
   name and the public Host produced 426/404 from the internal ingress.
6. The teardown runbook needed the full ARM audience in the MSI POST, braces around variables before
   `?api-version` in the URL, and must treat a post-delete 403 as completion.

## Teardown result

The demo was torn down early on 2026-12-02 for the phase 5 rebuild, after this evidence was captured.
The `destroy` workflow completed at 2026-12-02T19:51:51Z:

- `rg-meter-watch-demo` no longer exists
- no Automation accounts remain in `rg-meter-watch-tfstate`
- the demo Key Vault was purged
- the Terraform state storage account remains, by design
- a fresh 48-hour schedule will be armed by the next deployment

## Blog angles

- "A 48-hour Azure demo that deletes itself": cost cap, Teardown-as-code, identity scope.
- "What terraform plan did not catch": logs destination, PostgreSQL zone, workload profile drift.
- "Stable links across revisions": app FQDN vs revision FQDN.
- "Making MCP reviewable": the Explorer and sidecar boundary (after the rebuild).