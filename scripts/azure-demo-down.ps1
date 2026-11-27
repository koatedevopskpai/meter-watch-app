<#
.SYNOPSIS
    Deletes the Meter Watch demo resource group and verifies it is gone.

.DESCRIPTION
    The Terraform state storage account lives in a separate resource group and is intentionally
    kept for future deploys. Pass -KeyVaultName to purge a soft-deleted vault left by a manual
    resource group deletion.

.EXAMPLE
    ./scripts/azure-demo-down.ps1
#>
[CmdletBinding()]
param(
    [string]$ResourceGroup = "rg-meter-watch-demo",
    [string]$KeyVaultName,
    [string]$Location = "uksouth",
    [int]$TimeoutMinutes = 30
)

$ErrorActionPreference = "Stop"

if ((az group exists --name $ResourceGroup) -ne "true") {
    Write-Host "Resource group $ResourceGroup does not exist."
    return
}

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

if ($KeyVaultName) {
    Write-Host "Purging soft-deleted Key Vault $KeyVaultName..."
    az keyvault purge --name $KeyVaultName --location $Location --only-show-errors
}

Write-Host "Teardown complete."
