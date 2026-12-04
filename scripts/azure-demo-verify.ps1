[CmdletBinding()]
param(
    [Parameter(Mandatory = $true)]
    [string]$BaseUrl,
    [string]$ResourceGroup = "rg-meter-watch-demo",
    [string]$OutputPath
)

$ErrorActionPreference = "Stop"
$BaseUrl = $BaseUrl.TrimEnd("/")
$repoRoot = (Resolve-Path (Join-Path $PSScriptRoot "..")).Path
$script:checks = @()

function Add-Check {
    param(
        [string]$Name,
        [bool]$Ok,
        [string]$Detail
    )

    $script:checks += [pscustomobject]@{
        Name   = $Name
        Ok     = $Ok
        Detail = $Detail
    }
}

function Invoke-Request {
    param(
        [string]$Method,
        [string]$Url,
        $Body
    )

    try {
        $params = @{
            Method          = $Method
            Uri             = $Url
            UseBasicParsing = $true
            TimeoutSec      = 30
        }

        if ($null -ne $Body) {
            $params.Body = ($Body | ConvertTo-Json -Compress)
            $params.ContentType = "application/json"
        }

        $response = Invoke-WebRequest @params
        return [pscustomobject]@{
            Status = [int]$response.StatusCode
            Body   = $response.Content
        }
    }
    catch {
        $response = $_.Exception.Response
        if ($null -ne $response) {
            $reader = New-Object System.IO.StreamReader($response.GetResponseStream())
            return [pscustomobject]@{
                Status = [int]$response.StatusCode
                Body   = $reader.ReadToEnd()
            }
        }

        return [pscustomobject]@{
            Status = 0
            Body   = $_.Exception.Message
        }
    }
}

function Get-ResponseHeaders {
    param([string]$Url)

    $headers = @{}

    try {
        $response = Invoke-WebRequest -Method Head -Uri $Url -UseBasicParsing -TimeoutSec 30
        $raw = $response.Headers

        foreach ($key in $raw.Keys) {
            $value = $raw[$key]
            if ($value -is [System.Collections.IEnumerable] -and $value -isnot [string]) {
                $value = @($value) -join ", "
            }

            $headers[$key.ToString().ToLowerInvariant()] = [string]$value
        }
    }
    catch {
        # A missing header is reported by the caller as a failed check.
    }

    return $headers
}

Write-Host "Verifying $BaseUrl"
Write-Host ""

Add-Check "Public URL uses HTTPS" ($BaseUrl -like "https://*") $BaseUrl

$root = Invoke-Request -Method GET -Url "$BaseUrl/"
Add-Check "Web root returns 200" ($root.Status -eq 200) "HTTP $($root.Status)"
Add-Check "Web root serves Meter Watch" ($root.Body -match "<title>Meter Watch</title>") "title present"

$headers = Get-ResponseHeaders -Url "$BaseUrl/"
$csp = $headers["content-security-policy"]
$securityHeadersOk = (
    $csp -match "default-src 'self'" -and
    $csp -match "frame-ancestors 'none'" -and
    $csp -notmatch "unsafe-inline" -and
    $csp -notmatch "unsafe-eval" -and
    $headers["x-content-type-options"] -eq "nosniff" -and
    $headers["x-frame-options"] -eq "DENY" -and
    $headers["referrer-policy"] -eq "no-referrer" -and
    $headers["strict-transport-security"] -match "max-age=" -and
    $headers["permissions-policy"] -match "camera=\(\)"
)
Add-Check "Security headers present" $securityHeadersOk "csp=$(if ($csp) { 'set' } else { 'missing' }), nosniff=$($headers['x-content-type-options'])"
Add-Check "Server version hidden" ($headers["server"] -notmatch "nginx/\d") "server=$($headers['server'])"

$live = Invoke-Request -Method GET -Url "$BaseUrl/health/live"
$liveStatus = "unparseable"
try {
    $liveJson = $live.Body | ConvertFrom-Json
    $liveStatus = $liveJson.status
}
catch {
}
Add-Check "Liveness healthy" ($live.Status -eq 200 -and $liveStatus -eq "Healthy") "HTTP $($live.Status), status=$liveStatus"

$ready = Invoke-Request -Method GET -Url "$BaseUrl/health/ready"
$readyStatus = "unparseable"
try {
    $readyJson = $ready.Body | ConvertFrom-Json
    $readyStatus = $readyJson.status
}
catch {
}
Add-Check "Readiness healthy" ($ready.Status -eq 200 -and $readyStatus -eq "Healthy") "HTTP $($ready.Status), status=$readyStatus"

$config = Invoke-Request -Method GET -Url "$BaseUrl/api/config"
$configJson = $null
try {
    $configJson = $config.Body | ConvertFrom-Json
}
catch {
}
Add-Check "Writes disabled" ($config.Status -eq 200 -and $configJson.writesEnabled -eq $false) "writesEnabled=$($configJson.writesEnabled)"
Add-Check "Anomaly threshold published" ($config.Status -eq 200 -and $configJson.anomalyThresholdPercent -eq 20) "threshold=$($configJson.anomalyThresholdPercent)"

$properties = Invoke-Request -Method GET -Url "$BaseUrl/api/properties"
$propertyList = @()
try {
    $parsedProperties = $properties.Body | ConvertFrom-Json
    $propertyList = @($parsedProperties)
}
catch {
}
Add-Check "Three properties" ($properties.Status -eq 200 -and $propertyList.Count -eq 3) "count=$($propertyList.Count)"

$anomalies = Invoke-Request -Method GET -Url "$BaseUrl/api/anomalies"
$anomalyList = @()
try {
    $parsedAnomalies = $anomalies.Body | ConvertFrom-Json
    $anomalyList = @($parsedAnomalies)
}
catch {
}
$serials = ($anomalyList | ForEach-Object { $_.serialNumber }) -join ", "
$anomaliesOk = ($anomalyList.Count -eq 2) -and ($serials -match "E-1001") -and ($serials -match "W-3002")
Add-Check "Two seeded anomalies" ($anomalies.Status -eq 200 -and $anomaliesOk) "count=$($anomalyList.Count), serials=$serials"

$meterId = $null
if ($propertyList.Count -gt 0) {
    $detail = Invoke-Request -Method GET -Url "$BaseUrl/api/properties/$($propertyList[0].id)"
    try {
        $detailJson = $detail.Body | ConvertFrom-Json
        $meterId = $detailJson.meters[0].id
    }
    catch {
    }
}

if ($meterId) {
    $write = Invoke-Request -Method POST -Url "$BaseUrl/api/meters/$meterId/readings" -Body @{
        readingDate = "2026-01-15"
        value       = 10
    }
    Add-Check "Direct write returns 403" ($write.Status -eq 403) "HTTP $($write.Status)"
}
else {
    Add-Check "Direct write returns 403" $false "no meter id resolved"
}

$mcpTools = Invoke-Request -Method GET -Url "$BaseUrl/api/mcp/tools"
$mcpToolCount = 0
$mcpChatEnabled = $null
try {
    $mcpToolsJson = $mcpTools.Body | ConvertFrom-Json
    $mcpToolCount = @($mcpToolsJson.tools).Count
    $mcpChatEnabled = $mcpToolsJson.chatEnabled
}
catch {
}
Add-Check "MCP catalogue available" ($mcpTools.Status -eq 200 -and $mcpToolCount -ge 5) "tools=$mcpToolCount"
Add-Check "MCP chat disabled in public demo" ($mcpTools.Status -eq 200 -and $mcpChatEnabled -eq $false) "chatEnabled=$mcpChatEnabled"

$mcpToolNames = @()
try {
    $mcpToolNames = @($mcpToolsJson.tools | ForEach-Object { $_.name })
}
catch {
}
$writeToolsHidden = -not ($mcpToolNames -contains "preview_reading") -and -not ($mcpToolNames -contains "record_reading")
Add-Check "MCP write tools hidden" $writeToolsHidden "tools=$($mcpToolNames -join ',')"

$audit = Invoke-Request -Method GET -Url "$BaseUrl/api/audit/events"
Add-Check "Audit endpoint private in public demo" ($audit.Status -eq 404) "HTTP $($audit.Status)"

$mcpCall = Invoke-Request -Method POST -Url "$BaseUrl/api/mcp/tools/find_abnormal_use/invoke" -Body @{
    arguments = @{}
}
$mcpAnomalyCount = 0
$mcpTranscriptLeaks = $true
try {
    $mcpCallJson = $mcpCall.Body | ConvertFrom-Json
    $mcpAnomalyCount = @($mcpCallJson.result.structuredContent.items).Count
    $transcriptText = $mcpCallJson.transcript | ConvertTo-Json -Depth 12 -Compress
    $mcpTranscriptLeaks = $transcriptText -match "localhost:8081|\.internal\."
}
catch {
}
Add-Check "MCP read tool returns anomalies" ($mcpCall.Status -eq 200 -and $mcpAnomalyCount -eq 2) "count=$mcpAnomalyCount"
Add-Check "MCP transcript hides upstream endpoints" (-not $mcpTranscriptLeaks) "no internal endpoint"

$apiAppName = (az containerapp list -g $ResourceGroup --query "[?ends_with(name, '-api')].name | [0]" -o tsv 2>$null)
$mcpContainerCount = 0
if ($apiAppName) {
    $containerJson = az containerapp show -n $apiAppName.Trim() -g $ResourceGroup --query "properties.template.containers[].name" -o json 2>$null
    if ($LASTEXITCODE -eq 0 -and $containerJson) {
        $containers = $containerJson | ConvertFrom-Json
        $mcpContainerCount = @($containers | Where-Object { $_ -eq "mcp" }).Count
    }
}
Add-Check "MCP sidecar present" ($mcpContainerCount -eq 1) "mcp containers=$mcpContainerCount"


$webJson = az containerapp list -g $ResourceGroup --query "[?ends_with(name, '-web')].{name:name,external:properties.configuration.ingress.external}" -o json 2>$null
$webApps = @()
if ($LASTEXITCODE -eq 0 -and $webJson) {
    $parsedWebApps = $webJson | ConvertFrom-Json
    $webApps = @($parsedWebApps)
}
Add-Check "Web app is public" ($webApps.Count -eq 1 -and $webApps[0].external -eq $true) "count=$($webApps.Count)"

$apiJson = az containerapp list -g $ResourceGroup --query "[?ends_with(name, '-api')].{name:name,external:properties.configuration.ingress.external}" -o json 2>$null
$apiApps = @()
if ($LASTEXITCODE -eq 0 -and $apiJson) {
    $parsedApiApps = $apiJson | ConvertFrom-Json
    $apiApps = @($parsedApiApps)
}
Add-Check "API ingress is internal" ($apiApps.Count -eq 1 -and $apiApps[0].external -eq $false) "count=$($apiApps.Count)"

$pgJson = az postgres flexible-server list -g $ResourceGroup --query "[0].{name:name,public:network.publicNetworkAccess}" -o json 2>$null
$pg = $null
if ($LASTEXITCODE -eq 0 -and $pgJson) {
    $pg = $pgJson | ConvertFrom-Json
}
Add-Check "PostgreSQL public access disabled" ($null -ne $pg -and $pg.public -eq "Disabled") "publicNetworkAccess=$($pg.public)"

$peJson = az network private-endpoint list -g $ResourceGroup -o json 2>$null
$peCount = 0
if ($LASTEXITCODE -eq 0 -and $peJson) {
    $parsedEndpoints = $peJson | ConvertFrom-Json
    $peCount = @($parsedEndpoints).Count
}
Add-Check "Private endpoint present" ($peCount -ge 1) "count=$peCount"

$acrJson = az acr list -g $ResourceGroup --query "[0].{name:name,admin:adminUserEnabled}" -o json 2>$null
$acr = $null
if ($LASTEXITCODE -eq 0 -and $acrJson) {
    $acr = $acrJson | ConvertFrom-Json
}
Add-Check "ACR admin disabled" ($null -ne $acr -and $acr.admin -eq $false) "adminUserEnabled=$($acr.admin)"

$kvJson = az keyvault list -g $ResourceGroup --query "[0].{name:name,rbac:properties.enableRbacAuthorization}" -o json 2>$null
$kv = $null
if ($LASTEXITCODE -eq 0 -and $kvJson) {
    $kv = $kvJson | ConvertFrom-Json
}
Add-Check "Key Vault RBAC enabled" ($null -ne $kv -and $kv.rbac -eq $true) "enableRbacAuthorization=$($kv.rbac)"

$resourceJson = az resource list -g $ResourceGroup -o json 2>$null
$resourceCount = 0
if ($LASTEXITCODE -eq 0 -and $resourceJson) {
    $parsedResources = $resourceJson | ConvertFrom-Json
    $resourceCount = @($parsedResources).Count
}
Add-Check "Resource group populated" ($resourceCount -gt 0) "count=$resourceCount"

$passed = @($script:checks | Where-Object { $_.Ok }).Count
$failed = @($script:checks | Where-Object { -not $_.Ok }).Count
$timestamp = (Get-Date).ToUniversalTime().ToString("yyyy-MM-ddTHH:mm:ssZ")

foreach ($check in $script:checks) {
    $result = "FAIL"
    if ($check.Ok) {
        $result = "PASS"
    }

    $color = "Red"
    if ($check.Ok) {
        $color = "Green"
    }

    Write-Host ("[{0}] {1} - {2}" -f $result, $check.Name, $check.Detail) -ForegroundColor $color
}

if (-not $OutputPath) {
    $OutputPath = Join-Path $repoRoot ("docs\evidence\phase-5\smoke-{0}.md" -f (Get-Date).ToString("yyyyMMdd-HHmmss"))
}

New-Item -ItemType Directory -Force -Path (Split-Path $OutputPath -Parent) | Out-Null

$lines = @(
    "# Phase 5 smoke evidence",
    "",
    "- Timestamp: $timestamp",
    "- Base URL: $BaseUrl",
    "- Resource group: $ResourceGroup",
    "- Checks: $passed passed, $failed failed",
    "",
    "| Check | Result | Detail |",
    "|---|---|---|"
)

foreach ($check in $script:checks) {
    $result = "FAIL"
    if ($check.Ok) {
        $result = "PASS"
    }

    $detail = "$($check.Detail)" -replace "\|", "\|"
    $lines += "| $($check.Name) | $result | $detail |"
}

$lines += ""
$lines += "Cost and budget are reviewed in Cost Management; see the phase 4 evidence template."

[System.IO.File]::WriteAllText(
    $OutputPath,
    ($lines -join "`r`n"),
    (New-Object System.Text.UTF8Encoding($false)))

Write-Host ""
Write-Host "Evidence written to $OutputPath"

if ($failed -gt 0) {
    exit 1
}
