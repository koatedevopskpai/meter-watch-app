[CmdletBinding()]
param(
    [string]$Container = "mw-investigator-db",
    [int]$Port = 5435,
    [string]$Password = "localdev"
)

$ErrorActionPreference = "Stop"
$migrations = Join-Path $PSScriptRoot "..\src\mw_investigator\db\migrations"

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

Get-Content (Join-Path $migrations "0001_cases.sql") |
    docker exec -i $Container psql -U postgres -d investigator -v ON_ERROR_STOP=1
Get-Content (Join-Path $migrations "0001_grants.sql") |
    docker exec -i $Container psql -U postgres -d investigator -v ON_ERROR_STOP=1

Write-Host ""
Write-Host "Case store ready. Set:"
Write-Host "  `$env:INVESTIGATOR_TEST_APP_URL = `"postgresql://investigator_app:$Password@127.0.0.1:$Port/investigator`""
