output "vm_id" {
  description = "ID of the Linux VM"
  value       = azurerm_linux_virtual_machine.vm.id
}

output "vm_private_ip" {
  description = "Private IP inside snet-app"
  value       = azurerm_network_interface.vm.private_ip_address
}

output "public_ip" {
  description = "Static Public IP address"
  value       = data.azurerm_public_ip.pip.ip_address
}

output "dashboard_url" {
  description = "Web Dashboard & SignalR URL"
  value       = "http://${data.azurerm_public_ip.pip.fqdn}:8080"
}

output "mqtt_endpoint" {
  description = "MQTT broker host:port for your Shelly devices"
  value       = "${data.azurerm_public_ip.pip.fqdn}:1883"
}

output "ssh_command" {
  description = "Command to connect to the VM via SSH"
  value       = "ssh ${var.admin_username}@${data.azurerm_public_ip.pip.ip_address}"
}