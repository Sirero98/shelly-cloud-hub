data "azurerm_resource_group" "rg" {
  name = local.rg_name
}

data "azurerm_key_vault" "kv" {
  name                = local.kv_name
  resource_group_name = data.azurerm_resource_group.rg.name
}

data "azurerm_subnet" "app" {
  name                 = local.snet_name
  virtual_network_name = local.vnet_name
  resource_group_name  = data.azurerm_resource_group.rg.name
}

data "azurerm_public_ip" "pip" {
  name                = local.pip_name
  resource_group_name = data.azurerm_resource_group.rg.name
}