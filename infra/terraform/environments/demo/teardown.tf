data "azurerm_resource_group" "state" {
  name = var.state_resource_group_name
}

# Record the deployment time so the one-time schedule can be calculated from it.
# A new image tag resets the clock on a redeploy.
resource "time_static" "deploy_time" {
  triggers = {
    image_tag = var.image_tag
  }
}

resource "time_offset" "teardown" {
  base_rfc3339 = time_static.deploy_time.rfc3339
  offset_hours = var.teardown_hours

  triggers = {
    base  = time_static.deploy_time.rfc3339
    hours = tostring(var.teardown_hours)
  }
}

locals {
  # A pinned timestamp lets a code-only redeploy keep the original teardown deadline.
  teardown_at = var.teardown_at != "" ? var.teardown_at : time_offset.teardown.rfc3339
}

resource "azurerm_automation_account" "teardown" {
  name                         = "aa-${local.base}"
  location                     = data.azurerm_resource_group.state.location
  resource_group_name          = data.azurerm_resource_group.state.name
  sku_name                     = "Basic"
  local_authentication_enabled = false
  tags                         = local.tags

  identity {
    type = "SystemAssigned"
  }
}

resource "azurerm_automation_runbook" "teardown" {
  name                    = "teardown-demo"
  location                = data.azurerm_resource_group.state.location
  resource_group_name     = data.azurerm_resource_group.state.name
  automation_account_name = azurerm_automation_account.teardown.name
  runbook_type            = "PowerShell"
  log_progress            = true
  log_verbose             = false
  description             = "Delete the Meter Watch demo resource group after the demo window."
  content                 = file("${path.module}/runbooks/teardown-demo.ps1")
  tags                    = local.tags
}

resource "azurerm_automation_schedule" "teardown" {
  name                    = "teardown-once"
  resource_group_name     = data.azurerm_resource_group.state.name
  automation_account_name = azurerm_automation_account.teardown.name
  frequency               = "OneTime"
  start_time              = local.teardown_at
  timezone                = "Etc/UTC"
  description             = "One-time teardown ${var.teardown_hours} hours after deployment."
}

resource "azurerm_role_assignment" "teardown" {
  scope                = azurerm_resource_group.demo.id
  role_definition_name = "Contributor"
  principal_id         = azurerm_automation_account.teardown.identity[0].principal_id
}

resource "azurerm_automation_job_schedule" "teardown" {
  resource_group_name     = data.azurerm_resource_group.state.name
  automation_account_name = azurerm_automation_account.teardown.name
  runbook_name            = azurerm_automation_runbook.teardown.name
  schedule_name           = azurerm_automation_schedule.teardown.name

  parameters = {
    subscriptionid    = data.azurerm_client_config.current.subscription_id
    resourcegroupname = azurerm_resource_group.demo.name
  }

  depends_on = [azurerm_role_assignment.teardown]
}
