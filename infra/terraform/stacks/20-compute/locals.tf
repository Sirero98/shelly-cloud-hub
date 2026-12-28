locals {
  rg_name   = "rg-${var.project}-${var.environment}"
  kv_name   = "kv-${var.project}-${var.environment}-${var.unique_suffix}"
  vnet_name = "vnet-${var.project}-${var.environment}"
  snet_name = "snet-app"
  pip_name  = "pip-${var.project}-${var.environment}"

  nic_name = "nic-${var.project}-${var.environment}"
  vm_name  = "vm-${var.project}-${var.environment}"

  tags = merge(
    var.tags,
    {
      project     = "azure-${var.project}"
      environment = var.environment
      managed_by  = "terraform"
    }
  )
}