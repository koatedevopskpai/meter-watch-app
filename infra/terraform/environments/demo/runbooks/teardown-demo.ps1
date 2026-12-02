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

Write-Output "Identity endpoint: $env:IDENTITY_ENDPOINT"
Write-Output "Requesting an Azure Resource Manager token."

try {
    # The Automation sandbox exposes a local MSI endpoint. POST keeps the resource value
    # out of the query string and is the documented form for this endpoint.
    $tokenResponse = Invoke-RestMethod -Method Post -Uri $env:IDENTITY_ENDPOINT -Headers @{
        Metadata            = "true"
        "X-IDENTITY-HEADER" = $env:IDENTITY_HEADER
    } -ContentType "application/x-www-form-urlencoded" -Body @{ resource = "https://management.azure.com/" }

    Write-Output "Token acquired."
}
catch {
    $message = $_.Exception.Message
    $status = "no-response"
    $body = ""
    if ($null -ne $_.Exception.Response) {
        $status = $_.Exception.Response.StatusCode.value__
        try {
            $body = (New-Object System.IO.StreamReader($_.Exception.Response.GetResponseStream())).ReadToEnd()
        }
        catch {
        }
    }

    Write-Output "Token request failed: status=$status message=$message body=$body"
    throw
}

$headers = @{
    Authorization = "Bearer $($tokenResponse.access_token)"
}

$resourceGroupUri = "https://management.azure.com/subscriptions/${SubscriptionId}/resourcegroups/${ResourceGroupName}?api-version=2021-04-01"
Write-Output "Delete URI: [$resourceGroupUri]"

try {
    Invoke-RestMethod -Method Delete -Uri $resourceGroupUri -Headers $headers | Out-Null
    Write-Output "Delete request accepted for '$ResourceGroupName'."
}
catch {
    $message = $_.Exception.Message
    $status = "no-response"
    $body = ""
    if ($null -ne $_.Exception.Response) {
        $status = $_.Exception.Response.StatusCode.value__
        try {
            $body = (New-Object System.IO.StreamReader($_.Exception.Response.GetResponseStream())).ReadToEnd()
        }
        catch {
        }
    }

    if ($status -eq 404) {
        Write-Output "Resource group '$ResourceGroupName' is already absent."
        return
    }

    Write-Output "Delete request failed: status=$status message=$message body=$body"
    throw
}

for ($attempt = 1; $attempt -le 240; $attempt++) {
    Start-Sleep -Seconds 15

    try {
        Invoke-RestMethod -Method Get -Uri $resourceGroupUri -Headers $headers | Out-Null
        Write-Output "Resource group still deleting (attempt $attempt)."
    }
    catch {
        $message = $_.Exception.Message
        $status = "no-response"
        $body = ""
        if ($null -ne $_.Exception.Response) {
            $status = $_.Exception.Response.StatusCode.value__
            try {
                $body = (New-Object System.IO.StreamReader($_.Exception.Response.GetResponseStream())).ReadToEnd()
            }
            catch {
            }
        }

        if ($status -eq 404 -or $status -eq 403) {
            # The identity's only role is scoped to the resource group, so deleting the group
            # also removes its permission to read the group. ARM then returns 403 instead of 404.
            Write-Output "Resource group '$ResourceGroupName' is no longer visible (HTTP $status); teardown complete."
            return
        }

        Write-Output "Delete status check failed: status=$status message=$message body=$body"
        throw
    }
}

throw "Timed out waiting for resource group '$ResourceGroupName' to be deleted."
