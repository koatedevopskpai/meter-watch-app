output "web_url" {
  description = "Public HTTPS URL of the demo."
  value       = "https://${azurerm_container_app.web.ingress[0].fqdn}"
}

output "api_internal_fqdn" {
  description = "Internal FQDN of the API container app."
  value       = azurerm_container_app.api.ingress[0].fqdn
}

output "resource_group_name" {
  value = azurerm_resource_group.demo.name
}

output "acr_name" {
  value = azurerm_container_registry.main.name
}

output "acr_login_server" {
  value = azurerm_container_registry.main.login_server
}

output "postgres_fqdn" {
  value = azurerm_postgresql_flexible_server.main.fqdn
}

output "key_vault_uri" {
  value = azurerm_key_vault.main.vault_uri
}

output "application_insights_name" {
  value = azurerm_application_insights.main.name
}

output "bootstrap_job_name" {
  value = azurerm_container_app_job.bootstrap.name
}

output "api_image" {
  value = local.api_image
}

output "web_image" {
  value = local.web_image
}

output "teardown_at" {
  description = "UTC timestamp at which the demo resource group is scheduled for deletion."
  value       = time_offset.teardown.rfc3339
}

output "teardown_automation_account" {
  value = azurerm_automation_account.teardown.name
}

output "teardown_runbook" {
  value = azurerm_automation_runbook.teardown.name
}

output "teardown_schedule" {
  value = azurerm_automation_schedule.teardown.name
}

output "mcp_image" {
  value = local.mcp_image
}
