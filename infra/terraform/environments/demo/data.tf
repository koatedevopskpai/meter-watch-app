resource "random_password" "postgres" {
  length           = 24
  special          = true
  override_special = "-_"
  min_upper        = 2
  min_lower        = 2
  min_numeric      = 2
  min_special      = 1
}

resource "random_password" "runtime" {
  length      = 32
  special     = false
  min_upper   = 2
  min_lower   = 2
  min_numeric = 2
}

resource "azurerm_key_vault" "main" {
  name                          = "kv-${local.base}"
  location                      = azurerm_resource_group.demo.location
  resource_group_name           = azurerm_resource_group.demo.name
  tenant_id                     = data.azurerm_client_config.current.tenant_id
  sku_name                      = "standard"
  rbac_authorization_enabled    = true
  purge_protection_enabled      = false
  soft_delete_retention_days    = 7
  public_network_access_enabled = true

  network_acls {
    bypass         = "AzureServices"
    default_action = "Allow"
  }

  tags = local.tags
}

resource "azurerm_postgresql_flexible_server" "main" {
  name                          = "psql-${local.base}"
  location                      = azurerm_resource_group.demo.location
  resource_group_name           = azurerm_resource_group.demo.name
  version                       = "16"
  administrator_login           = var.postgres_admin_login
  administrator_password        = random_password.postgres.result
  sku_name                      = var.postgres_sku_name
  storage_mb                    = var.postgres_storage_mb
  backup_retention_days         = 7
  geo_redundant_backup_enabled  = false
  auto_grow_enabled             = false
  public_network_access_enabled = false

  tags = local.tags

  lifecycle {
    # Azure assigns an availability zone to a single-server deployment. Pinning or clearing
    # the zone later is rejected unless the standby zone is swapped, which this demo does not use.
    ignore_changes = [zone]
  }
}

resource "azurerm_private_endpoint" "postgres" {
  name                = "pe-${local.base}-postgres"
  location            = azurerm_resource_group.demo.location
  resource_group_name = azurerm_resource_group.demo.name
  subnet_id           = azurerm_subnet.private_endpoints.id

  private_service_connection {
    name                           = "psc-${local.base}-postgres"
    private_connection_resource_id = azurerm_postgresql_flexible_server.main.id
    subresource_names              = ["postgresqlServer"]
    is_manual_connection           = false
  }

  private_dns_zone_group {
    name                 = "postgres"
    private_dns_zone_ids = [azurerm_private_dns_zone.postgres.id]
  }

  tags = local.tags
}

resource "azurerm_key_vault_secret" "postgres_password" {
  name         = "postgres-admin-password"
  value        = random_password.postgres.result
  key_vault_id = azurerm_key_vault.main.id
  content_type = "text/plain"

  depends_on = [time_sleep.rbac]
}

resource "azurerm_key_vault_secret" "postgres_connection" {
  name         = "postgres-connection-string"
  value        = local.postgres_admin_connection_string
  key_vault_id = azurerm_key_vault.main.id
  content_type = "text/plain"

  depends_on = [time_sleep.rbac, azurerm_postgresql_flexible_server.main]
}

resource "azurerm_key_vault_secret" "postgres_runtime_connection" {
  name         = "postgres-runtime-connection-string"
  value        = local.postgres_runtime_connection_string
  key_vault_id = azurerm_key_vault.main.id
  content_type = "text/plain"

  depends_on = [time_sleep.rbac, azurerm_postgresql_flexible_server.main]
}

resource "azurerm_key_vault_secret" "postgres_runtime_password" {
  name         = "postgres-runtime-password"
  value        = random_password.runtime.result
  key_vault_id = azurerm_key_vault.main.id
  content_type = "text/plain"

  depends_on = [time_sleep.rbac]
}

resource "azurerm_key_vault_secret" "investigator_service_key" {
  count        = var.investigator_service_key == "" ? 0 : 1
  name         = "investigator-service-key"
  value        = var.investigator_service_key
  key_vault_id = azurerm_key_vault.main.id
  content_type = "text/plain"

  depends_on = [time_sleep.rbac]
}
