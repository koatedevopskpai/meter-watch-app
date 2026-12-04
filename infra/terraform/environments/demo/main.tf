data "azurerm_client_config" "current" {}

locals {
  base = "mw-${var.environment}-${random_string.suffix.result}"

  tags = {
    project     = "meter-watch"
    environment = var.environment
    managed_by  = "terraform"
    owner       = var.owner
  }

  api_image   = "${azurerm_container_registry.main.login_server}/meterwatch-api:${var.image_tag}"
  web_image   = "${azurerm_container_registry.main.login_server}/meterwatch-web:${var.image_tag}"
  mcp_image   = "${azurerm_container_registry.main.login_server}/meterwatch-mcp:${var.image_tag}"
  alert_email = var.alert_email != "" ? var.alert_email : var.budget_contact_email

  postgres_admin_connection_string = join(";", [
    "Host=${azurerm_postgresql_flexible_server.main.fqdn}",
    "Port=5432",
    "Database=meterwatch",
    "Username=${var.postgres_admin_login}",
    "Password=${random_password.postgres.result}",
    "SSL Mode=Require",
    "Trust Server Certificate=false",
  ])

  postgres_runtime_connection_string = join(";", [
    "Host=${azurerm_postgresql_flexible_server.main.fqdn}",
    "Port=5432",
    "Database=meterwatch",
    "Username=${var.postgres_runtime_login}",
    "Password=${random_password.runtime.result}",
    "SSL Mode=Require",
    "Trust Server Certificate=false",
  ])
}

resource "random_string" "suffix" {
  length  = 6
  upper   = false
  special = false
  numeric = true
}

resource "azurerm_resource_group" "demo" {
  name     = "rg-${var.name_prefix}-${var.environment}"
  location = var.location
  tags     = local.tags
}

resource "azurerm_virtual_network" "main" {
  name                = "vnet-${local.base}"
  location            = azurerm_resource_group.demo.location
  resource_group_name = azurerm_resource_group.demo.name
  address_space       = ["10.20.0.0/16"]
  tags                = local.tags
}

# Container Apps needs a dedicated subnet of at least /23, delegated to Microsoft.App/environments.
resource "azurerm_subnet" "container_apps" {
  name                 = "snet-container-apps"
  resource_group_name  = azurerm_resource_group.demo.name
  virtual_network_name = azurerm_virtual_network.main.name
  address_prefixes     = ["10.20.0.0/23"]

  delegation {
    name = "container-apps"

    service_delegation {
      name    = "Microsoft.App/environments"
      actions = ["Microsoft.Network/virtualNetworks/subnets/join/action"]
    }
  }
}

resource "azurerm_subnet" "private_endpoints" {
  name                              = "snet-private-endpoints"
  resource_group_name               = azurerm_resource_group.demo.name
  virtual_network_name              = azurerm_virtual_network.main.name
  address_prefixes                  = ["10.20.2.0/24"]
  private_endpoint_network_policies = "Disabled"
}

resource "azurerm_private_dns_zone" "postgres" {
  name                = "privatelink.postgres.database.azure.com"
  resource_group_name = azurerm_resource_group.demo.name
  tags                = local.tags
}

resource "azurerm_private_dns_zone_virtual_network_link" "postgres" {
  name                 = "link-${local.base}-postgres"
  private_dns_zone_id  = azurerm_private_dns_zone.postgres.id
  virtual_network_id   = azurerm_virtual_network.main.id
  registration_enabled = false
  tags                 = local.tags
}
