[CmdletBinding()]
param(
    [string]$TerraformDir
)

$ErrorActionPreference = "Stop"
$script:failures = @()
$script:warnings = @()

function Write-Pass { param([string]$Message) Write-Host "[PASS] $Message" -ForegroundColor Green }
function Write-Warn { param([string]$Message) Write-Host "[WARN] $Message" -ForegroundColor Yellow; $script:warnings += $Message }
function Write-Fail { param([string]$Message) Write-Host "[FAIL] $Message" -ForegroundColor Red; $script:failures += $Message }

$repoRoot = (Resolve-Path (Join-Path $PSScriptRoot "..")).Path
if (-not $TerraformDir) {
    $TerraformDir = Join-Path $repoRoot "infra\terraform\environments\demo"
}

Write-Host "Meter Watch Azure preflight"
Write-Host ""

if (Get-Command az -ErrorAction SilentlyContinue) {
    Write-Pass "Azure CLI found"
}
else {
    Write-Fail "Azure CLI not found"
}

if (Get-Command terraform -ErrorAction SilentlyContinue) {
    Write-Pass "Terraform found"
}
else {
    Write-Fail "Terraform not found"
}

$accountJson = az account show -o json 2>$null
if ($LASTEXITCODE -ne 0 -or -not $accountJson) {
    Write-Fail "Not signed in to Azure. Run: az login"
}
else {
    $account = $accountJson | ConvertFrom-Json
    Write-Pass "Subscription: $($account.name)"
    Write-Host "       Tenant: $($account.tenantId)"
    Write-Host "       User:   $($account.user.name)"
}

$userJson = az ad signed-in-user show --query "{id:id,upn:userPrincipalName}" -o json 2>$null
if ($LASTEXITCODE -eq 0 -and $userJson) {
    $user = $userJson | ConvertFrom-Json
    $rolesJson = az role assignment list --assignee $user.id --all --query "[].roleDefinitionName" -o json 2>$null
    $roles = @()
    if ($LASTEXITCODE -eq 0 -and $rolesJson) {
        $parsedRoles = $rolesJson | ConvertFrom-Json
        foreach ($role in $parsedRoles) {
            $roles += [string]$role
        }
    }

    if ($roles -contains "Owner") {
        Write-Pass "Owner role found"
    }
    elseif ($roles -contains "Contributor") {
        Write-Pass "Contributor role found"
    }
    else {
        Write-Warn "No Owner/Contributor direct role found; group-inherited roles may not appear here"
    }

    if ($roles -contains "Owner" -or $roles -contains "User Access Administrator") {
        Write-Pass "Can create role assignments"
    }
    else {
        Write-Fail "Owner or User Access Administrator is required for the Terraform role assignments"
    }
}
else {
    Write-Warn "Could not resolve the signed-in user; role check skipped (service principal?)"
}

$providers = @(
    "Microsoft.App",
    "Microsoft.Automation",
    "Microsoft.DBforPostgreSQL",
    "Microsoft.ContainerRegistry",
    "Microsoft.KeyVault",
    "Microsoft.OperationalInsights",
    "Microsoft.Insights",
    "Microsoft.Network",
    "Microsoft.Storage"
)

foreach ($provider in $providers) {
    $state = az provider show --namespace $provider --query registrationState -o tsv 2>$null
    if ($LASTEXITCODE -ne 0 -or -not $state) {
        Write-Warn "$provider registration state unknown"
    }
    elseif ($state.Trim() -eq "Registered") {
        Write-Pass "$provider registered"
    }
    else {
        Write-Warn "$provider is $($state.Trim()); apply will register it"
    }
}

$tfVersion = terraform version -json 2>$null
if ($LASTEXITCODE -eq 0 -and $tfVersion) {
    $tf = $tfVersion | ConvertFrom-Json
    Write-Pass "Terraform $($tf.terraform_version)"
}

$backend = Join-Path $TerraformDir "backend.tf"
if (Test-Path $backend) {
    Write-Pass "Remote state backend.tf present"
}
else {
    Write-Warn "backend.tf missing; run scripts/bootstrap-azure.ps1 or pass -AllowLocalState to the deploy script"
}

$tfvars = Join-Path $TerraformDir "terraform.tfvars"
if (Test-Path $tfvars) {
    Write-Pass "terraform.tfvars present"
}
else {
    Write-Warn "terraform.tfvars missing; defaults will be used and budget alerts will be skipped"
}

# Validate in a throwaway copy so the real directory keeps its backend initialization.
$validateDir = Join-Path ([System.IO.Path]::GetTempPath()) ("mw-preflight-" + [guid]::NewGuid().ToString("N"))
New-Item -ItemType Directory -Path $validateDir | Out-Null
try {
    Get-ChildItem -Path $TerraformDir -File -Filter *.tf | Copy-Item -Destination $validateDir
    $lockFile = Join-Path $TerraformDir ".terraform.lock.hcl"
    if (Test-Path $lockFile) {
        Copy-Item $lockFile -Destination $validateDir
    }

    $runbookDir = Join-Path $TerraformDir "runbooks"
    if (Test-Path $runbookDir) {
        Copy-Item $runbookDir -Destination $validateDir -Recurse
    }

    Push-Location $validateDir
    try {
        terraform init -backend=false -input=false 2>&1 | Out-Null
        if ($LASTEXITCODE -ne 0) {
            Write-Fail "terraform init failed"
        }
        else {
            $validateOutput = terraform validate -no-color 2>&1
            if ($LASTEXITCODE -eq 0) {
                Write-Pass "terraform validate passed"
            }
            else {
                Write-Fail "terraform validate failed: $validateOutput"
            }
        }
    }
    finally {
        Pop-Location
    }
}
finally {
    Remove-Item $validateDir -Recurse -Force -ErrorAction SilentlyContinue
}

$gitStatus = git -C $repoRoot status --porcelain 2>$null
if ($LASTEXITCODE -eq 0 -and -not $gitStatus) {
    Write-Pass "Git working tree clean"
}
else {
    Write-Warn "Git working tree has uncommitted changes"
}

Write-Host ""
if ($script:failures.Count -gt 0) {
    Write-Host "Preflight failed with $($script:failures.Count) failure(s) and $($script:warnings.Count) warning(s)." -ForegroundColor Red
    exit 1
}

Write-Host "Preflight passed with $($script:warnings.Count) warning(s)." -ForegroundColor Green
