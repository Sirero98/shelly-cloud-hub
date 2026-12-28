output "resource_group_name" {
  description = "Name of the shared Azure Resource Group"
  value       = azurerm_resource_group.rg.name
}

output "resource_group_id" {
  description = "Resource ID of the shared Azure Resource Group"
  value       = azurerm_resource_group.rg.id
}

output "key_vault_name" {
  description = "Name of the Azure Key Vault"
  value       = azurerm_key_vault.kv.name
}

output "key_vault_id" {
  description = "Resource ID of the Azure Key Vault"
  value       = azurerm_key_vault.kv.id
}

output "key_vault_uri" {
  description = "Base URI of the Azure Key Vault"
  value       = azurerm_key_vault.kv.vault_uri
}

output "mqtt_pass_secret_name" {
  description = "Name of the Key Vault secret storing the Mosquitto password"
  value       = azurerm_key_vault_secret.mqtt_pass.name
}