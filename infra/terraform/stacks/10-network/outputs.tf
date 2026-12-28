output "vnet_name" {
  description = "Name of the Virtual Network"
  value       = azurerm_virtual_network.vnet.name
}

output "subnet_id" {
  description = "ID of the application subnet"
  value       = azurerm_subnet.app.id
}

output "public_ip_id" {
  description = "ID of the static Public IP"
  value       = azurerm_public_ip.pip.id
}

output "public_ip_address" {
  description = "Static Public IP address"
  value       = azurerm_public_ip.pip.ip_address
}

output "public_ip_fqdn" {
  description = "Public DNS name assigned by Azure"
  value       = azurerm_public_ip.pip.fqdn
}

output "nsg_id" {
  description = "ID of the Network Security Group"
  value       = azurerm_network_security_group.nsg.id
}