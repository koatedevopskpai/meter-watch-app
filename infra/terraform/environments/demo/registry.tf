resource "azurerm_container_registry" "main" {
  name                          = "acr${replace(var.name_prefix, "-", "")}${random_string.suffix.result}"
  location                      = azurerm_resource_group.demo.location
  resource_group_name           = azurerm_resource_group.demo.name
  sku                           = "Basic"
  admin_enabled                 = false
  public_network_access_enabled = true
  tags                          = local.tags
}

resource "azurerm_user_assigned_identity" "app" {
  name                = "id-${local.base}"
  location            = azurerm_resource_group.demo.location
  resource_group_name = azurerm_resource_group.demo.name
  tags                = local.tags
}

resource "azurerm_role_assignment" "acr_pull" {
  scope                = azurerm_container_registry.main.id
  role_definition_name = "AcrPull"
  principal_id         = azurerm_user_assigned_identity.app.principal_id
}

resource "azurerm_role_assignment" "kv_secrets" {
  scope                = azurerm_key_vault.main.id
  role_definition_name = "Key Vault Secrets User"
  principal_id         = azurerm_user_assigned_identity.app.principal_id
}

# The principal running Terraform must be able to write the two secrets.
resource "azurerm_role_assignment" "deployer_kv" {
  scope                = azurerm_key_vault.main.id
  role_definition_name = "Key Vault Secrets Officer"
  principal_id         = data.azurerm_client_config.current.object_id
}

# Azure RBAC is eventually consistent; give the data-plane roles time before the apps start.
resource "time_sleep" "rbac" {
  create_duration = "60s"

  triggers = {
    acr_pull   = azurerm_role_assignment.acr_pull.id
    kv_secrets = azurerm_role_assignment.kv_secrets.id
    deployer   = azurerm_role_assignment.deployer_kv.id
  }
}
