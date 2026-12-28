locals {
  rg_name = "rg-${var.project}-${var.environment}"
  tags = merge(
    var.tags,
    {
      project     = "azure-${var.project}"
      environment = var.environment
      managed_by  = "terraform"
    }
  )
  kv_name = "kv-${var.project}-${var.environment}-${var.unique_suffix}"
}
