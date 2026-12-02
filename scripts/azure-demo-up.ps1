[CmdletBinding()]
param(
    [string]$ImageTag,
    [switch]$SkipBuild,
    [switch]$AllowLocalState
)

$ErrorActionPreference = "Stop"
$repoRoot = (Resolve-Path (Join-Path $PSScriptRoot "..")).Path
$terraformDir = Join-Path $repoRoot "infra\terraform\environments\demo"

if (-not $ImageTag) {
    $ImageTag = (git -C $repoRoot rev-parse HEAD).Trim()
}

if (-not (Test-Path (Join-Path $terraformDir "backend.tf")) -and -not $AllowLocalState) {
    throw "backend.tf is missing. Run scripts/bootstrap-azure.ps1 first, or pass -AllowLocalState for a throwaway deploy."
}

& (Join-Path $PSScriptRoot "azure-demo-preflight.ps1")
if ($LASTEXITCODE -ne 0) {
    throw "Preflight failed. Fix the failures above before deploying."
}

Push-Location $terraformDir
try {
    Write-Host ""
    Write-Host "==> terraform init"
    terraform init -input=false
    if ($LASTEXITCODE -ne 0) {
        throw "terraform init failed"
    }

    Write-Host "==> Creating resource group and registry"
    terraform apply -input=false -auto-approve `
        -target=azurerm_resource_group.demo `
        -target=azurerm_container_registry.main
    if ($LASTEXITCODE -ne 0) {
        throw "Targeted apply failed"
    }

    $acrName = (terraform output -raw acr_name).Trim()

    if (-not $SkipBuild) {
        Push-Location $repoRoot
        try {
            Write-Host "==> Building API image in ACR ($acrName)"
            az acr build `
                --registry $acrName `
                --image "meterwatch-api:$ImageTag" `
                --file api/MeterWatch.Api/Dockerfile `
                .
            if ($LASTEXITCODE -ne 0) {
                throw "API image build failed"
            }

            Write-Host "==> Building web image in ACR ($acrName)"
            az acr build `
                --registry $acrName `
                --image "meterwatch-web:$ImageTag" `
                --file web/Dockerfile `
                web
            if ($LASTEXITCODE -ne 0) {
                throw "Web image build failed"
            }

            Write-Host "==> Building MCP image in ACR ($acrName)"
            az acr build `
                --registry $acrName `
                --image "meterwatch-mcp:$ImageTag" `
                --file mcp/MeterWatch.Mcp/Dockerfile `
                .
            if ($LASTEXITCODE -ne 0) {
                throw "MCP image build failed"
            }
        }
        finally {
            Pop-Location
        }
    }

    Write-Host "==> Applying the demo stack"
    terraform apply -input=false -auto-approve -var "image_tag=$ImageTag"
    if ($LASTEXITCODE -ne 0) {
        throw "Terraform apply failed"
    }

    $jobName = (terraform output -raw bootstrap_job_name).Trim()
    $resourceGroup = (terraform output -raw resource_group_name).Trim()

    Write-Host "==> Starting database bootstrap job ($jobName)"
    az containerapp job start --name $jobName --resource-group $resourceGroup --output none
    if ($LASTEXITCODE -ne 0) {
        throw "Could not start the bootstrap job"
    }

    $deadline = (Get-Date).AddMinutes(15)
    $status = "Unknown"

    while ((Get-Date) -lt $deadline) {
        $status = (az containerapp job execution list `
                --name $jobName `
                --resource-group $resourceGroup `
                --query "[0].properties.status" -o tsv 2>$null).Trim()

        Write-Host "    bootstrap: $status"

        if ($status -eq "Succeeded") {
            break
        }

        if ($status -eq "Failed") {
            throw "Bootstrap job failed. Inspect: az containerapp job execution list --name $jobName --resource-group $resourceGroup"
        }

        Start-Sleep -Seconds 10
    }

    if ($status -ne "Succeeded") {
        throw "Timed out waiting for the bootstrap job"
    }

    $webUrl = (terraform output -raw web_url).Trim()

    Write-Host "==> Verifying the demo"
    & (Join-Path $PSScriptRoot "azure-demo-verify.ps1") -BaseUrl $webUrl -ResourceGroup $resourceGroup
    if ($LASTEXITCODE -ne 0) {
        throw "Smoke verification failed"
    }

    $teardownAt = (terraform output -raw teardown_at).Trim()

    Write-Host ""
    Write-Host "Demo ready: $webUrl" -ForegroundColor Green
    Write-Host "Scheduled teardown: $teardownAt (UTC)" -ForegroundColor Yellow
}
finally {
    Pop-Location
}
