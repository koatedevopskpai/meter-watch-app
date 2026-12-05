[CmdletBinding()]
param(
    [string]$Container = "mw-investigator-db",
    [int]$Port = 5435,
    [string]$Password = "localdev"
)

$ErrorActionPreference = "Stop"

docker rm -f $Container 2>$null | Out-Null
docker run -d --name $Container `
    -e "POSTGRES_PASSWORD=$Password" `
    -e "POSTGRES_DB=investigator" `
    -p "127.0.0.1:$Port`:5432" `
    postgres:16-alpine | Out-Null

$ready = $false
for ($i = 0; $i -lt 60; $i++) {
    docker exec $Container pg_isready -U postgres -d investigator 2>$null | Out-Null
    if ($LASTEXITCODE -eq 0) {
        $ready = $true
        break
    }
    Start-Sleep -Seconds 1
}

if (-not $ready) {
    throw "PostgreSQL did not become ready in $Container."
}

$exists = (docker exec $Container psql -U postgres -d investigator -tAc "select 1 from pg_roles where rolname='investigator_app'" | Out-String).Trim()
if ($exists -ne "1") {
    docker exec $Container psql -U postgres -d investigator -v ON_ERROR_STOP=1 `
        -c "create role investigator_app login password '$Password'" | Out-Null
}

Push-Location (Join-Path $PSScriptRoot "..")
try {
    $env:INVESTIGATOR_DATABASE_URL = "postgresql://postgres:$Password@127.0.0.1:$Port/investigator"
    uv run python -m mw_investigator.db.migrate
}
finally {
    Remove-Item Env:\INVESTIGATOR_DATABASE_URL -ErrorAction SilentlyContinue
    Pop-Location
}

Write-Host ""
Write-Host "Case store ready. Set:"
Write-Host "  `$env:INVESTIGATOR_TEST_APP_URL = `"postgresql://investigator_app:$Password@127.0.0.1:$Port/investigator`""
