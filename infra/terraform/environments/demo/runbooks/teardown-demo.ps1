param(
    [Parameter(Mandatory = $true)]
    [string]$SubscriptionId,

    [Parameter(Mandatory = $true)]
    [string]$ResourceGroupName,

    [switch]$WhatIf
)

$ErrorActionPreference = "Stop"

Write-Output "Teardown starting for resource group '$ResourceGroupName' at $(Get-Date -Format o)."

if ($WhatIf) {
    Write-Output "WhatIf: would delete resource group '$ResourceGroupName' and stop."
    return
}

if (-not $env:IDENTITY_ENDPOINT -or -not $env:IDENTITY_HEADER) {
    throw "Managed identity endpoint is not available in this runbook context."
}

$tokenUri = "$($env:IDENTITY_ENDPOINT)?resource=management.azure.com/"
$tokenResponse = Invoke-RestMethod -Method Get -Uri $tokenUri -Headers @{
    Metadata            = "true"
    "X-IDENTITY-HEADER" = $env:IDENTITY_HEADER
}

$headers = @{
    Authorization = "Bearer $($tokenResponse.access_token)"
}

$resourceGroupUri = "https://management.azure.com/subscriptions/$SubscriptionId/resourcegroups/$ResourceGroupName?api-version=2021-04-01"

try {
    Invoke-RestMethod -Method Delete -Uri $resourceGroupUri -Headers $headers | Out-Null
    Write-Output "Delete request accepted for '$ResourceGroupName'."
}
catch {
    $status = $_.Exception.Response.StatusCode.value__
    if ($status -eq 404) {
        Write-Output "Resource group '$ResourceGroupName' is already absent."
        return
    }

    throw
}

for ($attempt = 1; $attempt -le 240; $attempt++) {
    Start-Sleep -Seconds 15

    try {
        Invoke-RestMethod -Method Get -Uri $resourceGroupUri -Headers $headers | Out-Null
        Write-Output "Resource group still deleting (attempt $attempt)."
    }
    catch {
        if ($_.Exception.Response.StatusCode.value__ -eq 404) {
            Write-Output "Resource group '$ResourceGroupName' deleted after $attempt checks."
            return
        }

        throw
    }
}

throw "Timed out waiting for resource group '$ResourceGroupName' to be deleted."
