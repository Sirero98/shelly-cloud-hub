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

variable "home_ip_cidr" {
  description = "Public IP CIDR of your home network for SSH and MQTT access (e.g. 1.2.3.4/32)"
  type        = string

  validation {
    condition     = can(cidrhost(var.home_ip_cidr, 0))
    error_message = "home_ip_cidr must be a valid CIDR block (for example: 1.2.3.4/32)."
  }
}

variable "app_allowed_cidr" {
  description = "Allowed source CIDR for the web dashboard (port 8080). Defaults to '*' for mobile/4G access."
  type        = string
  default     = "*"
}

variable "unique_suffix" {
  description = "Short alphanumeric suffix (3-6 chars) for globally unique Azure names (Key Vault and Public DNS)"
  type        = string

  validation {
    condition     = can(regex("^[a-z0-9]{3,6}$", var.unique_suffix))
    error_message = "unique_suffix must be 3 to 6 lowercase alphanumeric characters (e.g.'a1b2')."
  }
}