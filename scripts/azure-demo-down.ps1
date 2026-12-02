<#
.SYNOPSIS
    Deletes the Meter Watch demo resource group and verifies it is gone.

.DESCRIPTION
    The Terraform state storage account lives in a separate resource group and is intentionally
    kept for future deploys. The one-time teardown Automation account also lives there; it is
    removed here so an early or repeated teardown leaves nothing behind. Pass -KeyVaultName to
    purge a soft-deleted vault left by a manual resource group deletion.

.EXAMPLE
    ./scripts/azure-demo-down.ps1
#>
[CmdletBinding()]
param(
    [string]$ResourceGroup = "rg-meter-watch-demo",
    [string]$StateResourceGroup = "rg-meter-watch-tfstate",
    [string]$KeyVaultName,
    [string]$Location = "uksouth",
    [int]$TimeoutMinutes = 30
)

$ErrorActionPreference = "Stop"

if ((az group exists --name $ResourceGroup) -eq "true") {
    Write-Host "Deleting resource group $ResourceGroup..."
    az group delete --name $ResourceGroup --yes --no-wait --output none

    $deadline = (Get-Date).AddMinutes($TimeoutMinutes)
    while ((az group exists --name $ResourceGroup) -eq "true") {
        if ((Get-Date) -gt $deadline) {
            throw "Timed out waiting for $ResourceGroup to be deleted."
        }

        Write-Host "    still deleting..."
        Start-Sleep -Seconds 15
    }

    Write-Host "Resource group deleted."
}
else {
    Write-Host "Resource group $ResourceGroup does not exist."
}

# Remove the scheduled teardown account even when the resource group was already deleted by it.
if ((az group exists --name $StateResourceGroup) -eq "true") {
    $accountIds = az resource list `
        --resource-group $StateResourceGroup `
        --resource-type "Microsoft.Automation/automationAccounts" `
        --query "[?tags.project=='meter-watch'].id" -o tsv

    foreach ($accountId in @($accountIds)) {
        if (-not $accountId) {
            continue
        }

        Write-Host "Removing teardown automation account $accountId..."
        az resource delete --ids $accountId --output none
    }
}

if ($KeyVaultName) {
    Write-Host "Purging soft-deleted Key Vault $KeyVaultName..."
    az keyvault purge --name $KeyVaultName --location $Location --only-show-errors
}

Write-Host "Teardown complete."
