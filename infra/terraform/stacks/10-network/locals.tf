locals {
  rg_name   = "rg-${var.project}-${var.environment}"
  vnet_name = "vnet-${var.project}-${var.environment}"
  snet_name = "snet-app"
  pip_name  = "pip-${var.project}-${var.environment}"
  nsg_name  = "nsg-${var.project}-${var.environment}"

  tags = merge(
    var.tags,
    {
      project     = "azure-${var.project}"
      environment = var.environment
      managed_by  = "terraform"
    }
  )
}