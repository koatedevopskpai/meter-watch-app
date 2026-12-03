resource "azurerm_log_analytics_workspace" "main" {
  name                = "log-${local.base}"
  location            = azurerm_resource_group.demo.location
  resource_group_name = azurerm_resource_group.demo.name
  sku                 = "PerGB2018"
  retention_in_days   = 30
  daily_quota_gb      = 1
  tags                = local.tags
}

resource "azurerm_application_insights" "main" {
  name                 = "appi-${local.base}"
  location             = azurerm_resource_group.demo.location
  resource_group_name  = azurerm_resource_group.demo.name
  workspace_id         = azurerm_log_analytics_workspace.main.id
  application_type     = "web"
  retention_in_days    = 30
  daily_data_cap_in_gb = 1
  sampling_percentage  = 100
  tags                 = local.tags
}

resource "azurerm_monitor_action_group" "alerts" {
  count               = local.alert_email != "" ? 1 : 0
  name                = "ag-${local.base}"
  resource_group_name = azurerm_resource_group.demo.name
  short_name          = "meterwatch"
  tags                = local.tags

  email_receiver {
    name                    = "demo-owner"
    email_address           = local.alert_email
    use_common_alert_schema = true
  }
}

resource "azurerm_monitor_metric_alert" "api_5xx" {
  count               = local.alert_email != "" ? 1 : 0
  name                = "alert-${local.base}-api-5xx"
  resource_group_name = azurerm_resource_group.demo.name
  scopes              = [azurerm_container_app.api.id]
  description         = "The Meter Watch API is returning 5xx responses."
  severity            = 2
  frequency           = "PT1M"
  window_size         = "PT5M"
  auto_mitigate       = false
  tags                = local.tags

  criteria {
    metric_namespace = "Microsoft.App/containerApps"
    metric_name      = "Requests"
    aggregation      = "Total"
    operator         = "GreaterThan"
    threshold        = 5

    dimension {
      name     = "statusCodeCategory"
      operator = "Include"
      values   = ["5xx"]
    }
  }

  action {
    action_group_id = azurerm_monitor_action_group.alerts[0].id
  }
}

resource "azurerm_monitor_metric_alert" "api_latency" {
  count               = local.alert_email != "" ? 1 : 0
  name                = "alert-${local.base}-api-latency"
  resource_group_name = azurerm_resource_group.demo.name
  scopes              = [azurerm_container_app.api.id]
  description         = "The Meter Watch API average response time is above two seconds."
  severity            = 3
  frequency           = "PT1M"
  window_size         = "PT5M"
  auto_mitigate       = false
  tags                = local.tags

  criteria {
    metric_namespace = "Microsoft.App/containerApps"
    metric_name      = "ResponseTime"
    aggregation      = "Average"
    operator         = "GreaterThan"
    threshold        = 2000
  }

  action {
    action_group_id = azurerm_monitor_action_group.alerts[0].id
  }
}
