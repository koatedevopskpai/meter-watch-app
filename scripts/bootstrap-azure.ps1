<#
.SYNOPSIS
    Creates the Terraform state storage and the GitHub OIDC identity for the Meter Watch demo.

.DESCRIPTION
    Run once per subscription. It creates:
      - a resource group and storage account for Terraform remote state
      - an Entra application and service principal for GitHub Actions
      - federated credentials for main, pull requests and the "demo" environment
      - Contributor and User Access Administrator at subscription scope
      - Storage Blob Data Contributor on the state account
      - infra/terraform/environments/demo/backend.tf

    The subscription-scoped User Access Administrator role is required because Terraform
    creates role assignments for the managed identity. Prefer a dedicated demo subscription.

.EXAMPLE
    ./scripts/bootstrap-azure.ps1 -GitHubRepo koatedevopskpai/meter-watch-app
#>
[CmdletBinding()]
param(
    [string]$SubscriptionId,
    [string]$GitHubRepo = "koatedevopskpai/meter-watch-app",
    [string]$GitHubOwnerId,
    [string]$GitHubRepoId,
    [string]$Location = "uksouth",
    [string]$StateResourceGroup = "rg-meter-watch-tfstate",
    [string]$StateStorageAccount,
    [string]$StateContainer = "tfstate",
    [string]$AppDisplayName = "meter-watch-github"
)

$ErrorActionPreference = "Stop"

if (-not $SubscriptionId) {
    $SubscriptionId = az account show --query id -o tsv
}

az account set --subscription $SubscriptionId | Out-Null
$TenantId = az account show --query tenantId -o tsv

# GitHub presents an immutable OIDC subject that includes the owner and repository IDs.
# Resolve them with gh when available; otherwise require explicit parameters.
if (-not $GitHubOwnerId -or -not $GitHubRepoId) {
    if (Get-Command gh -ErrorAction SilentlyContinue) {
        $repoInfoJson = gh api "repos/$GitHubRepo" --jq "{ownerId: .owner.id, repoId: .id}" 2>$null
        if ($LASTEXITCODE -eq 0 -and $repoInfoJson) {
            $repoInfo = $repoInfoJson | ConvertFrom-Json
            $GitHubOwnerId = "$($repoInfo.ownerId)"
            $GitHubRepoId = "$($repoInfo.repoId)"
        }
    }
}

if (-not $GitHubOwnerId -or -not $GitHubRepoId) {
    throw "GitHub owner and repository IDs are required for immutable OIDC subjects. Pass -GitHubOwnerId and -GitHubRepoId, or install and authenticate GitHub CLI."
}

$repoParts = $GitHubRepo -split '/', 2
if ($repoParts.Count -ne 2) {
    throw "GitHubRepo must be in owner/name form."
}

$subjectRepo = "repo:$($repoParts[0])@$GitHubOwnerId/$($repoParts[1])@$GitHubRepoId"

if (-not $StateStorageAccount) {
    $existingStateAccount = az storage account list --resource-group $StateResourceGroup --query "[0].name" -o tsv 2>$null
    if ($LASTEXITCODE -eq 0 -and $existingStateAccount) {
        $StateStorageAccount = $existingStateAccount.Trim()
    }
    else {
        $suffix = -join ((97..122) + (48..57) | Get-Random -Count 8 | ForEach-Object { [char]$_ })
        $StateStorageAccount = "stmw$suffix"
    }
}

if ($StateStorageAccount.Length -lt 3 -or $StateStorageAccount.Length -gt 24) {
    throw "State storage account name must be 3-24 characters."
}

Write-Host "Subscription : $SubscriptionId"
Write-Host "Tenant       : $TenantId"
Write-Host "State account: $StateStorageAccount"
Write-Host ""

Write-Host "==> Creating state resource group"
az group create `
    --name $StateResourceGroup `
    --location $Location `
    --tags project=meter-watch purpose=terraform-state `
    --output none

Write-Host "==> Creating state storage account"
$existingStorage = az storage account show `
    --name $StateStorageAccount `
    --resource-group $StateResourceGroup `
    --query "name" -o tsv 2>$null

if ($existingStorage) {
    Write-Host "    $StateStorageAccount already exists"
}
else {
    az storage account create `
        --name $StateStorageAccount `
        --resource-group $StateResourceGroup `
        --location $Location `
        --sku Standard_LRS `
        --kind StorageV2 `
        --min-tls-version TLS1_2 `
        --https-only true `
        --allow-blob-public-access false `
        --tags project=meter-watch purpose=terraform-state `
        --output none
}

$StorageId = az storage account show `
    --name $StateStorageAccount `
    --resource-group $StateResourceGroup `
    --query id -o tsv

$StorageKey = az storage account keys list `
    --account-name $StateStorageAccount `
    --resource-group $StateResourceGroup `
    --query "[0].value" -o tsv

Write-Host "==> Ensuring state container"
$containerExists = az storage container exists `
    --name $StateContainer `
    --account-name $StateStorageAccount `
    --account-key $StorageKey `
    --query "exists" -o tsv 2>$null

if ($containerExists -ne "true") {
    az storage container create `
        --name $StateContainer `
        --account-name $StateStorageAccount `
        --account-key $StorageKey `
        --auth-mode key `
        --output none
}
else {
    Write-Host "    $StateContainer already exists"
}

Write-Host "==> Creating Entra application"
$AppId = az ad app list --display-name $AppDisplayName --query "[0].appId" -o tsv
if (-not $AppId) {
    $AppId = az ad app create --display-name $AppDisplayName --query appId -o tsv
}

$SpId = az ad sp list --filter "appId eq '$AppId'" --query "[0].id" -o tsv
if (-not $SpId) {
    $SpId = az ad sp create --id $AppId --query id -o tsv
}

Write-Host "==> Ensuring federated credentials"
$subjects = @(
    @{ Name = "github-main-immutable"; Subject = "${subjectRepo}:ref:refs/heads/main" },
    @{ Name = "github-pr-immutable"; Subject = "${subjectRepo}:pull_request" },
    @{ Name = "github-environment-demo-immutable"; Subject = "${subjectRepo}:environment:demo" }
)

$existingCredentials = az ad app federated-credential list --id $AppId --query "[].name" -o tsv

foreach ($legacyName in @("github-main", "github-pr", "github-environment-demo")) {
    if ($existingCredentials -contains $legacyName) {
        az ad app federated-credential delete --id $AppId --federated-credential-id $legacyName --output none
        Write-Host "    removed legacy $legacyName"
    }
}

foreach ($credential in $subjects) {
    if ($existingCredentials -contains $credential.Name) {
        Write-Host "    $($credential.Name) already exists"
        continue
    }

    $parameters = @{
        name      = $credential.Name
        issuer    = "https://token.actions.githubusercontent.com"
        subject   = $credential.Subject
        audiences = @("api://AzureADTokenExchange")
    } | ConvertTo-Json -Compress

    $temp = [System.IO.Path]::GetTempFileName()
    try {
        [System.IO.File]::WriteAllText(
            $temp,
            $parameters,
            (New-Object System.Text.UTF8Encoding($false)))
        az ad app federated-credential create `
            --id $AppId `
            --parameters "@$temp" `
            --output none
        Write-Host "    created $($credential.Name)"
    }
    finally {
        Remove-Item $temp -Force -ErrorAction SilentlyContinue
    }
}

Write-Host "==> Ensuring role assignments"
$SubscriptionScope = "/subscriptions/$SubscriptionId"

function Ensure-RoleAssignment {
    param(
        [string]$Role,
        [string]$Scope
    )

    $existing = az role assignment list `
        --assignee $SpId `
        --role $Role `
        --scope $Scope `
        --query "[0].id" -o tsv

    if ($existing) {
        Write-Host "    $Role already assigned"
        return
    }

    az role assignment create `
        --assignee-object-id $SpId `
        --assignee-principal-type ServicePrincipal `
        --role $Role `
        --scope $Scope `
        --output none
    Write-Host "    assigned $Role"
}

Ensure-RoleAssignment -Role "Contributor" -Scope $SubscriptionScope
Ensure-RoleAssignment -Role "User Access Administrator" -Scope $SubscriptionScope
Ensure-RoleAssignment -Role "Storage Blob Data Contributor" -Scope $StorageId

Write-Host "==> Writing backend.tf"
$backendPath = Join-Path $PSScriptRoot "..\infra\terraform\environments\demo\backend.tf"
$backendConfig = @"
terraform {
  backend "azurerm" {
    resource_group_name  = "$StateResourceGroup"
    storage_account_name = "$StateStorageAccount"
    container_name       = "$StateContainer"
    key                  = "meter-watch-demo.tfstate"
    use_azuread_auth     = true
  }
}
"@

[System.IO.File]::WriteAllText(
    (Resolve-Path (Split-Path $backendPath -Parent)).Path + "\backend.tf",
    $backendConfig,
    (New-Object System.Text.UTF8Encoding($false)))

Write-Host ""
Write-Host "Bootstrap complete."
Write-Host ""
Write-Host "Add these GitHub repository secrets:"
Write-Host "  AZURE_CLIENT_ID       = $AppId"
Write-Host "  AZURE_TENANT_ID       = $TenantId"
Write-Host "  AZURE_SUBSCRIPTION_ID = $SubscriptionId"
Write-Host ""
Write-Host "Add these GitHub repository variables:"
Write-Host "  TF_STATE_RESOURCE_GROUP  = $StateResourceGroup"
Write-Host "  TF_STATE_STORAGE_ACCOUNT = $StateStorageAccount"
Write-Host "  TF_STATE_CONTAINER       = $StateContainer"
Write-Host ""
Write-Host "Backend file: $backendPath"
