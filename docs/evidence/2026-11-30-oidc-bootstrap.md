# Phase 4 evidence: Azure bootstrap and OIDC plan

- Date: 30 November 2026
- Status: bootstrap complete, OIDC plan green, demo **not applied**
- Demo spend: none

## Bootstrap

| Item | Value |
|---|---|
| State resource group | `rg-meter-watch-tfstate` |
| State storage account | `stmwtpibedg6` |
| State container | `tfstate` |
| Entra application | `meter-watch-github` |
| Federated credentials | `github-main-immutable`, `github-pr-immutable`, `github-environment-demo-immutable` |
| Roles | Contributor and User Access Administrator at subscription scope; Storage Blob Data Contributor on the state account |
| Local backend | `infra/terraform/environments/demo/backend.tf` (gitignored) |

GitHub repository secrets and variables were set from the bootstrap output. The `demo` environment
was created so the workflow can use its environment-scoped OIDC subject.

## OIDC issue and fix

The first plan run (`46351822010`) failed at `azure/login@v2` with:

```text
AADSTS700213: No matching federated identity record found for presented assertion subject
repo:koatedevopskpai@301555429/meter-watch-app@1475175454:environment:demo
```

GitHub now presents an **immutable subject** containing the owner and repository IDs. The bootstrap
had created classic subjects (`repo:owner/repo:environment:demo`), which no longer match.

Fix:

- Added credentials for the immutable subjects for `main`, pull requests and the `demo` environment.
- Removed the three classic credentials.
- Updated `scripts/bootstrap-azure.ps1` to resolve the owner and repository IDs with `gh api` (or
  accept `-GitHubOwnerId` / `-GitHubRepoId`) and to clean up legacy credentials.

## Successful validation

Second plan run: `46351955067` — **passed in 34 seconds**.

| Step | Result |
|---|---|
| `azure/login@v2` via OIDC | Passed |
| `terraform fmt -check` | Passed |
| `terraform init` with remote state | Passed |
| `terraform validate` | Passed |
| `terraform plan` | Passed |
| Apply | **Not run** |

## Idempotency fixes

The bootstrap rerun exposed two issues, both fixed:

1. It generated a new state storage account instead of reusing the existing one. It now reuses the
   first account in the state resource group.
2. `az storage account create` warns when the account exists, which aborted under
   `ErrorActionPreference=Stop`. It now checks for the account and container first.

A duplicate storage account created during testing (`stmwfpy6u875`) was deleted. The backend and
GitHub variables both point at `stmwtpibedg6`.

## Current Azure footprint

- State resource group and storage account only.
- No demo resource group, ACR, PostgreSQL, Container Apps, Key Vault or App Insights.
- No demo run rate; state storage is negligible.

## Next

Choose the demo window, then run the `deploy` workflow or `scripts/azure-demo-up.ps1`. The first
deployment creates 27 resources and takes roughly 15–25 minutes.
