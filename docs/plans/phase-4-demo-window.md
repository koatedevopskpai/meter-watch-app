# Phase 4 runbook: public read-only demo

- Status: Scaffolded, awaiting the demo window
- Depends on: phase 3 Terraform validated, repository pushed
- Target: 48 hours live, roughly $4-8 total
- Hard rule: the public API stays read-only

## 1. Before the window

| Check | Command | Expected |
|---|---|---|
| Azure login | `az account show` | Correct subscription |
| Terraform | `terraform version` | 1.15.x |
| State backend | `Test-Path infra/terraform/environments/demo/backend.tf` | True after bootstrap |
| Preflight | `./scripts/azure-demo-preflight.ps1` | No failures |
| Local tests | `dotnet test`, `npm test` in `web` and `tests/e2e` | Green |
| Git | `git status` | Clean, pushed |

If `backend.tf` is missing, run the one-time bootstrap first:

```powershell
./scripts/bootstrap-azure.ps1 -GitHubRepo koatedevopskpai/meter-watch-app
```

That creates the state storage account, the Entra application, federated credentials and the
subscription-scope roles. It does not create the demo.

Decide and record the window before applying:

- Start date and time.
- Teardown date and time.
- Who is responsible for teardown.
- Budget amount and alert email.

## 2. Deploy

### Option A: GitHub Actions (preferred after bootstrap)

1. Add the three secrets and three variables printed by the bootstrap script.
2. Run **Actions → azure-demo → Run workflow → deploy**.
3. The workflow creates the registry, builds both images with ACR Tasks, applies the rest, runs the
   bootstrap job and prints the URL.

### Option B: local deploy

```powershell
./scripts/azure-demo-up.ps1
```

The script:

1. Runs the preflight.
2. Applies the resource group and ACR.
3. Builds `meterwatch-api` and `meterwatch-web` tagged with the current commit.
4. Applies the full stack.
5. Starts the bootstrap job and waits for success.
6. Runs the smoke verifier and prints the URL.

Use `-SkipBuild` to redeploy an existing image tag, or `-AllowLocalState` only for a throwaway
deployment without remote state.

The first deployment takes roughly 15–25 minutes, mostly PostgreSQL and Container Apps provisioning.

## 3. Verify

```powershell
./scripts/azure-demo-verify.ps1 -BaseUrl https://<web-fqdn>
```

The verifier checks:

- HTTPS web root returns 200 and serves Meter Watch.
- `/health/live` and `/health/ready` are healthy.
- `/api/config` reports `writesEnabled: false`.
- Three properties and two seeded anomalies are present.
- A direct write returns `403`.
- The web container app is public; the API container app is internal only.
- PostgreSQL public network access is disabled.
- A private endpoint exists.
- ACR admin is disabled.
- Key Vault uses RBAC.

It writes a markdown report to `docs/evidence/phase-4/` and exits non-zero on any failure.

Run the read-only browser suite against the live URL:

```powershell
cd tests/e2e
$env:E2E_BASE_URL = "https://<web-fqdn>"
npm run test:demo
```

This runs the console, responsive, accessibility and read-only specs on desktop and at 375px. It
does not start Compose and does not write to the database. The two write-form checks skip
themselves when `/api/config` reports writes disabled, so the live run is 16 passed and 4 skipped.

## 4. Capture evidence

Copy the verifier report and add:

- Window start and end.
- Public URL and deployed commit SHA.
- Image tag and ACR name.
- `terraform output` for `web_url`, `api_internal_fqdn`, `postgres_fqdn`.
- Screenshots at desktop and 375px.
- Read-only proof: `/api/config` and the `403` response.
- Private database proof: `publicNetworkAccess=Disabled` and the private endpoint.
- Cost estimate and actual spend at teardown.
- Teardown timestamp and the confirmation that the resource group is gone.

Use `docs/evidence/phase-4/README.md` as the template.

## 5. Operate

Once during the 48-hour window (and any time the URL is shared), run:

```powershell
./scripts/azure-demo-verify.ps1 -BaseUrl https://<web-fqdn>
```

Also check:

- Container App revisions and restarts.
- PostgreSQL CPU, storage and connections.
- Application Insights failures and response times.
- Cost Management against the budget.
- That `Features:WritesEnabled` is still `false`.

Do not change thresholds, add write access or enable public PostgreSQL access during the window.

## 6. Teardown

### Automatic, Terraform-managed

The demo Terraform provisions a one-time teardown in the persistent state resource group:

- Azure Automation account `aa-mw-demo-*`
- PowerShell runbook `teardown-demo`
- One-time schedule at deploy + `teardown_hours` (default 48)
- System-assigned identity with `Contributor` on the demo resource group only

After deployment, read the timestamp:

```powershell
terraform -chdir=infra/terraform/environments/demo output -raw teardown_at
```

At that time the runbook deletes `rg-meter-watch-demo`, waits for the deletion to finish and stops.
The Automation account and state storage remain in `rg-meter-watch-tfstate`; both are free or
pennies. If you tear down early, the scheduled run will find the resource group absent and exit.

The runbook authenticates with the account's system-assigned identity and calls Azure Resource
Manager directly, so it does not depend on installed Az modules. Its identity has `Contributor` on
the demo resource group only.

Before trusting the timer, run the runbook once against a throwaway resource group. The production
identity is scoped to the demo resource group, so grant it the same role on the test group:

```powershell
$account = terraform -chdir=infra/terraform/environments/demo output -raw teardown_automation_account
$principalId = az automation account show --automation-account-name $account `
  --resource-group rg-meter-watch-tfstate --query identity.principalId -o tsv

az group create --name rg-mw-teardown-test --location uksouth
$scope = az group show --name rg-mw-teardown-test --query id -o tsv
az role assignment create --assignee-object-id $principalId `
  --assignee-principal-type ServicePrincipal --role Contributor --scope $scope

$sub = az account show --query id -o tsv
az automation runbook start --automation-account-name $account `
  --resource-group rg-meter-watch-tfstate --name teardown-demo `
  --parameters subscriptionid=$sub resourcegroupname=rg-mw-teardown-test

az automation job list --automation-account-name $account `
  --resource-group rg-meter-watch-tfstate -o table
```

The job should end `Completed`, log the delete request, and then report that the group is no longer
visible (HTTP 403) because deleting the group also removes the identity's scoped role. The test
group disappears; the demo is untouched. The `az automation` commands come from the experimental
CLI extension.

If your user cannot read Terraform state, take the account name from the deploy workflow log instead
of the `terraform output` command.

The automatic teardown deletes the resource group but not the Terraform state. After it fires, run
the `destroy` workflow (or `./scripts/azure-demo-down.ps1`) once to clear the state and remove the
Automation account. Both are safe when the resource group is already gone.

### Manual fallback

Preferred:

```powershell
./scripts/azure-demo-down.ps1 -KeyVaultName <vault-name>
```

Or run **Actions → azure-demo → destroy**. The state storage account remains; the demo resource
group, database, registry, vault, apps and private endpoint are removed.

After teardown, verify:

```powershell
az group exists --name rg-meter-watch-demo
az resource list --resource-group rg-meter-watch-demo
az keyvault list-deleted --query "[].name"
```

Expected: group `false`, no resources, no demo vault left soft-deleted (purge it if the script did
not).

Record the final cost in the evidence file and close the window.

## 7. Failure handling

| Failure | Action |
|---|---|
| Image pull fails | Check AcrPull role propagation; wait, then restart the revision |
| Bootstrap job fails | Read job logs; check private DNS and the PostgreSQL private endpoint |
| API not ready | Check `/health/ready`; confirm the bootstrap job created the database |
| Web 502 | Check the internal API FQDN and nginx `API_UPSTREAM` |
| Cost above budget | Scale down or tear down immediately; do not wait for the window to end |
| Any write succeeds publicly | Tear down immediately; investigate `Features:WritesEnabled` and the key |

## 8. Go/no-go

Go only when:

- Preflight has no failures.
- The state backend exists and is reachable.
- The window and teardown owner are recorded.
- `teardown_hours` is 48 and the one-time schedule will be created by Terraform.
- The runbook has been tested against a throwaway resource group.
- The budget alert is configured.
- The read-only switch is `false` in `terraform.tfvars` or defaults.
- You are ready to tear down on the agreed date.
