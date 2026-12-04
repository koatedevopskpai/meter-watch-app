resource "azurerm_container_app_environment" "main" {
  name                       = "cae-${local.base}"
  location                   = azurerm_resource_group.demo.location
  resource_group_name        = azurerm_resource_group.demo.name
  logs_destination           = "log-analytics"
  log_analytics_workspace_id = azurerm_log_analytics_workspace.main.id
  infrastructure_subnet_id   = azurerm_subnet.container_apps.id
  tags                       = local.tags

  # Azure returns the implicit Consumption profile even when it is not configured.
  lifecycle {
    ignore_changes = [workload_profile]
  }

  depends_on = [azurerm_subnet.container_apps]
}

resource "azurerm_container_app" "api" {
  name                         = "ca-${local.base}-api"
  container_app_environment_id = azurerm_container_app_environment.main.id
  resource_group_name          = azurerm_resource_group.demo.name
  revision_mode                = "Single"
  tags                         = local.tags

  identity {
    type         = "UserAssigned"
    identity_ids = [azurerm_user_assigned_identity.app.id]
  }

  registry {
    server   = azurerm_container_registry.main.login_server
    identity = azurerm_user_assigned_identity.app.id
  }

  secret {
    name                = "postgres-connection"
    identity            = azurerm_user_assigned_identity.app.id
    key_vault_secret_id = azurerm_key_vault_secret.postgres_runtime_connection.versionless_id
  }

  dynamic "secret" {
    for_each = var.investigator_service_key == "" ? [] : [1]
    content {
      name                = "investigator-service-key"
      identity            = azurerm_user_assigned_identity.app.id
      key_vault_secret_id = azurerm_key_vault_secret.investigator_service_key[0].versionless_id
    }
  }

  template {
    min_replicas = var.api_min_replicas
    max_replicas = var.api_max_replicas

    container {
      name   = "api"
      image  = local.api_image
      cpu    = 0.5
      memory = "1Gi"

      env {
        name  = "ASPNETCORE_ENVIRONMENT"
        value = "Production"
      }

      env {
        name  = "ASPNETCORE_URLS"
        value = "http://+:8080"
      }

      env {
        name        = "ConnectionStrings__MeterWatch"
        secret_name = "postgres-connection"
      }

      env {
        name  = "Features__WritesEnabled"
        value = tostring(var.writes_enabled)
      }

      env {
        name  = "Features__AllowUnsafeLocalOverrides"
        value = "false"
      }

      env {
        name  = "Database__AutoMigrate"
        value = "false"
      }

      env {
        name  = "Seed__Enabled"
        value = "false"
      }

      env {
        name  = "APPLICATIONINSIGHTS_CONNECTION_STRING"
        value = azurerm_application_insights.main.connection_string
      }

      env {
        name  = "Mcp__Enabled"
        value = "true"
      }

      dynamic "env" {
        for_each = var.investigator_service_key == "" ? [] : [1]
        content {
          name        = "Features__InvestigatorServiceKey"
          secret_name = "investigator-service-key"
        }
      }

      env {
        name  = "Mcp__ServerUrl"
        value = "http://localhost:8081/mcp"
      }

      env {
        name  = "LlmChat__Enabled"
        value = "false"
      }

      env {
        name  = "Anomaly__ThresholdPercent"
        value = tostring(var.anomaly_threshold_percent)
      }

      liveness_probe {
        transport               = "HTTP"
        port                    = 8080
        path                    = "/health/live"
        initial_delay           = 10
        interval_seconds        = 15
        failure_count_threshold = 3
      }

      readiness_probe {
        transport               = "HTTP"
        port                    = 8080
        path                    = "/health/ready"
        initial_delay           = 5
        interval_seconds        = 10
        failure_count_threshold = 3
        success_count_threshold = 1
      }

      startup_probe {
        transport               = "HTTP"
        port                    = 8080
        path                    = "/health/live"
        initial_delay           = 5
        interval_seconds        = 5
        failure_count_threshold = 30
      }
    }

    container {
      name   = "mcp"
      image  = local.mcp_image
      cpu    = 0.25
      memory = "0.5Gi"

      env {
        name  = "ASPNETCORE_URLS"
        value = "http://+:8081"
      }

      env {
        name  = "METERWATCH_API_URL"
        value = "http://localhost:8080"
      }

      env {
        name  = "METERWATCH_WRITES_ENABLED"
        value = tostring(var.writes_enabled)
      }

      env {
        name  = "METERWATCH_THRESHOLD_PERCENT"
        value = tostring(var.anomaly_threshold_percent)
      }

      liveness_probe {
        transport               = "HTTP"
        port                    = 8081
        path                    = "/health"
        initial_delay           = 5
        interval_seconds        = 15
        failure_count_threshold = 3
      }

      readiness_probe {
        transport               = "HTTP"
        port                    = 8081
        path                    = "/health"
        initial_delay           = 3
        interval_seconds        = 10
        failure_count_threshold = 3
        success_count_threshold = 1
      }
    }
  }

  ingress {
    external_enabled           = false
    target_port                = 8080
    transport                  = "http"
    allow_insecure_connections = true

    traffic_weight {
      percentage      = 100
      latest_revision = true
    }
  }

  depends_on = [time_sleep.rbac, azurerm_postgresql_flexible_server.main]
}

resource "azurerm_container_app" "web" {
  name                         = "ca-${local.base}-web"
  container_app_environment_id = azurerm_container_app_environment.main.id
  resource_group_name          = azurerm_resource_group.demo.name
  revision_mode                = "Single"
  tags                         = local.tags

  identity {
    type         = "UserAssigned"
    identity_ids = [azurerm_user_assigned_identity.app.id]
  }

  registry {
    server   = azurerm_container_registry.main.login_server
    identity = azurerm_user_assigned_identity.app.id
  }

  template {
    min_replicas = var.web_min_replicas
    max_replicas = var.web_max_replicas

    container {
      name   = "web"
      image  = local.web_image
      cpu    = 0.25
      memory = "0.5Gi"

      env {
        name  = "API_UPSTREAM"
        value = azurerm_container_app.api.ingress[0].fqdn
      }

      env {
        name  = "WRITE_API_KEY"
        value = ""
      }
    }
  }

  ingress {
    external_enabled           = true
    target_port                = 8080
    transport                  = "http"
    allow_insecure_connections = false

    traffic_weight {
      percentage      = 100
      latest_revision = true
    }
  }

  depends_on = [time_sleep.rbac, azurerm_container_app.api]
}

resource "azurerm_container_app_job" "bootstrap" {
  name                         = "caj-${local.base}-bootstrap"
  location                     = azurerm_resource_group.demo.location
  resource_group_name          = azurerm_resource_group.demo.name
  container_app_environment_id = azurerm_container_app_environment.main.id
  replica_timeout_in_seconds   = 900
  replica_retry_limit          = 1
  tags                         = local.tags

  identity {
    type         = "UserAssigned"
    identity_ids = [azurerm_user_assigned_identity.app.id]
  }

  registry {
    server   = azurerm_container_registry.main.login_server
    identity = azurerm_user_assigned_identity.app.id
  }

  secret {
    name                = "postgres-connection"
    identity            = azurerm_user_assigned_identity.app.id
    key_vault_secret_id = azurerm_key_vault_secret.postgres_connection.versionless_id
  }

  secret {
    name                = "postgres-runtime-password"
    identity            = azurerm_user_assigned_identity.app.id
    key_vault_secret_id = azurerm_key_vault_secret.postgres_runtime_password.versionless_id
  }

  manual_trigger_config {
    parallelism              = 1
    replica_completion_count = 1
  }

  template {
    container {
      name   = "bootstrap"
      image  = local.api_image
      cpu    = 0.5
      memory = "1Gi"
      args   = ["--bootstrap"]

      env {
        name  = "ASPNETCORE_ENVIRONMENT"
        value = "Production"
      }

      env {
        name        = "ConnectionStrings__MeterWatch"
        secret_name = "postgres-connection"
      }

      env {
        name  = "Database__RuntimeUser"
        value = var.postgres_runtime_login
      }

      env {
        name        = "Database__RuntimePassword"
        secret_name = "postgres-runtime-password"
      }

      env {
        name  = "Features__WritesEnabled"
        value = "false"
      }

      env {
        name  = "Features__AllowUnsafeLocalOverrides"
        value = "false"
      }

      env {
        name  = "Database__AutoMigrate"
        value = "false"
      }

      env {
        name  = "Seed__Enabled"
        value = "true"
      }

      env {
        name  = "APPLICATIONINSIGHTS_CONNECTION_STRING"
        value = azurerm_application_insights.main.connection_string
      }
    }
  }

  depends_on = [time_sleep.rbac, azurerm_postgresql_flexible_server.main]
}

resource "time_static" "budget_start" {}

resource "azurerm_consumption_budget_resource_group" "demo" {
  count = var.budget_contact_email != "" ? 1 : 0

  name              = "budget-${local.base}"
  resource_group_id = azurerm_resource_group.demo.id
  amount            = var.budget_amount
  time_grain        = "Monthly"

  time_period {
    start_date = formatdate("YYYY-MM-01'T'00:00:00Z", time_static.budget_start.rfc3339)
  }

  notification {
    enabled        = true
    operator       = "GreaterThan"
    threshold      = 80
    threshold_type = "Actual"
    contact_emails = [var.budget_contact_email]
  }

  notification {
    enabled        = true
    operator       = "GreaterThan"
    threshold      = 100
    threshold_type = "Actual"
    contact_emails = [var.budget_contact_email]
  }
}
