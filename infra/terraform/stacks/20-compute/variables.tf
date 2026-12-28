variable "subscription_id" {
  description = "Azure subscription ID"
  type        = string
}

variable "location" {
  description = "Azure region slug for the resources (e.g. westeurope, northeurope, spaincentral, eastus)"
  type        = string
  default     = "westeurope"

  validation {
    condition     = can(regex("^[a-z0-9]+$", var.location))
    error_message = "Location must be a valid lowercase Azure region slug (e.g. 'westeurope', 'spaincentral', 'eastus')."
  }
}

variable "project" {
  description = "Project name for the resources"
  type        = string
}

variable "environment" {
  description = "Environment for the resources"
  type        = string
}

variable "tags" {
  description = "Tags for the resources"
  type        = map(string)
  default     = {}
}

variable "vm_size" {
  description = "Azure VM size"
  type        = string
  default     = "Standard_B2s"
}

variable "admin_username" {
  description = "Linux admin username for SSH access"
  type        = string
  default     = "azureuser"
}

variable "ssh_public_key_path" {
  description = "Path to your local SSH public key (.pub)"
  type        = string
  default     = "~/.ssh/id_ed25519.pub"
}

variable "mqtt_user" {
  description = "Username for Mosquitto MQTT broker"
  type        = string
  default     = "shellyuser"
}

variable "unique_suffix" {
  description = "Short alphanumeric suffix (3-6 chars) for globally unique Azure names (Key Vault and Public DNS)"
  type        = string

  validation {
    condition     = can(regex("^[a-z0-9]{3,6}$", var.unique_suffix))
    error_message = "unique_suffix must be 3 to 6 lowercase alphanumeric characters (e.g.'a1b2')."
  }
}