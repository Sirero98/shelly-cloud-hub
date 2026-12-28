resource "azurerm_public_ip" "pip" {
  name                = local.pip_name
  location            = data.azurerm_resource_group.rg.location
  resource_group_name = data.azurerm_resource_group.rg.name
  allocation_method   = "Static"
  sku                 = "Standard"
  domain_name_label   = "${var.project}-${var.environment}-${var.unique_suffix}"
  tags                = local.tags
}