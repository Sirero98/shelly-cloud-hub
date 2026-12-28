#!/usr/bin/env bash
# Day-0 Fork & New-Environment Bootstrap for ShellyCloudHub.
# Provisions:
#   1. Azure Storage Account + 'tfstate' blob container (Entra ID auth)
#   2. User-Assigned Managed Identity + Immutable GitHub OIDC Federated Credential
#   3. Azure RBAC assignments (Storage Blob Data, Contributor, RBAC Admin)
#   4. GitHub Environment ('dev') Secrets & Variables via GitHub CLI ('gh')
#   5. Local gitignored Terraform config files (if not already present)
set -euo pipefail

for bin in az gh jq curl openssl; do
  if ! command -v "$bin" >/dev/null 2>&1; then
    echo "Error: required CLI '$bin' is not installed or not in PATH." >&2
    exit 1
  fi
done

TF_PROJECT="${TF_PROJECT:-shellyhub}"
TF_ENVIRONMENT="${TF_ENVIRONMENT:-dev}"
TF_LOCATION="${TF_LOCATION:-westeurope}"
TF_UNIQUE_SUFFIX="${TF_UNIQUE_SUFFIX:-$(openssl rand -hex 2)}"
TFSTATE_RG="${TFSTATE_RG:-rg-${TF_PROJECT}-tfstate}"
TFSTATE_SA="${TFSTATE_STORAGE_ACCOUNT:-st${TF_PROJECT}tf${TF_UNIQUE_SUFFIX}}"
IDENTITY_NAME="${IDENTITY_NAME:-id-github-${TF_PROJECT}}"
FED_CRED_NAME="fc-github-env-${TF_ENVIRONMENT}"

REPO_FULL="${GITHUB_REPO:-$(gh repo view --json nameWithOwner --jq .nameWithOwner)}"
SUBSCRIPTION_ID="$(az account show --query id -o tsv)"
TENANT_ID="$(az account show --query tenantId -o tsv)"
SIGNED_IN_USER_OID="$(az ad signed-in-user show --query id -o tsv)"
HOME_IP_CIDR="${HOME_IP_CIDR:-$(curl -fsSL https://ifconfig.me)/32}"

SSH_PUB_FILE="${SSH_PUBLIC_KEY_PATH:-}"
if [[ -z "$SSH_PUB_FILE" ]]; then
  if [[ -f "${HOME}/.ssh/id_ed25519.pub" ]]; then
    SSH_PUB_FILE="${HOME}/.ssh/id_ed25519.pub"
  elif [[ -f "${HOME}/.ssh/id_rsa.pub" ]]; then
    SSH_PUB_FILE="${HOME}/.ssh/id_rsa.pub"
  else
    echo "Error: no SSH public key found at ~/.ssh/id_ed25519.pub or ~/.ssh/id_rsa.pub." >&2
    echo "Generate one with: ssh-keygen -t ed25519" >&2
    exit 1
  fi
fi
SSH_PUBLIC_KEY="$(cat "$SSH_PUB_FILE")"

OIDC_SUB_PREFIX="$(gh api "repos/${REPO_FULL}/actions/oidc/customization/sub" --jq '.sub_claim_prefix // empty' 2>/dev/null || true)"
if [[ -z "$OIDC_SUB_PREFIX" ]]; then
  OIDC_SUB_PREFIX="repo:${REPO_FULL}"
fi
OIDC_SUBJECT="${OIDC_SUB_PREFIX}:environment:${TF_ENVIRONMENT}"

echo "==> Bootstrapping '${REPO_FULL}' (env=${TF_ENVIRONMENT}, location=${TF_LOCATION}, suffix=${TF_UNIQUE_SUFFIX})"
echo "    OIDC Subject : ${OIDC_SUBJECT}"
echo "    State Storage: ${TFSTATE_RG} / ${TFSTATE_SA}"

az group create --name "$TFSTATE_RG" --location "$TF_LOCATION" -o none

az storage account create \
  --name "$TFSTATE_SA" \
  --resource-group "$TFSTATE_RG" \
  --location "$TF_LOCATION" \
  --sku Standard_LRS \
  --min-tls-version TLS1_2 \
  --allow-blob-public-access false \
  -o none

SA_ID="$(az storage account show --name "$TFSTATE_SA" --resource-group "$TFSTATE_RG" --query id -o tsv)"

az role assignment create \
  --assignee-object-id "$SIGNED_IN_USER_OID" \
  --assignee-principal-type User \
  --role "Storage Blob Data Owner" \
  --scope "$SA_ID" \
  -o none 2>/dev/null || true

az identity create \
  --name "$IDENTITY_NAME" \
  --resource-group "$TFSTATE_RG" \
  --location "$TF_LOCATION" \
  -o none

CLIENT_ID="$(az identity show --name "$IDENTITY_NAME" --resource-group "$TFSTATE_RG" --query clientId -o tsv)"
PRINCIPAL_ID="$(az identity show --name "$IDENTITY_NAME" --resource-group "$TFSTATE_RG" --query principalId -o tsv)"

az identity federated-credential create \
  --name "$FED_CRED_NAME" \
  --identity-name "$IDENTITY_NAME" \
  --resource-group "$TFSTATE_RG" \
  --issuer "https://token.actions.githubusercontent.com" \
  --subject "$OIDC_SUBJECT" \
  --audiences "api://AzureADTokenExchange" \
  -o none

az role assignment create \
  --assignee-object-id "$PRINCIPAL_ID" \
  --assignee-principal-type ServicePrincipal \
  --role "Storage Blob Data Contributor" \
  --scope "$SA_ID" \
  -o none 2>/dev/null || true

# Note: Scoped to Subscription for dedicated sandbox/Landing Zone subscriptions.
# For shared corporate subscriptions, pre-create rg-${TF_PROJECT}-${TF_ENVIRONMENT} and scope roles to that RG.
az role assignment create \
  --assignee-object-id "$PRINCIPAL_ID" \
  --assignee-principal-type ServicePrincipal \
  --role "Contributor" \
  --scope "/subscriptions/${SUBSCRIPTION_ID}" \
  -o none 2>/dev/null || true

az role assignment create \
  --assignee-object-id "$PRINCIPAL_ID" \
  --assignee-principal-type ServicePrincipal \
  --role "Role Based Access Control Administrator" \
  --scope "/subscriptions/${SUBSCRIPTION_ID}" \
  -o none 2>/dev/null || true

echo "==> Waiting 20s for Entra ID Storage RBAC propagation before creating 'tfstate' container..."
sleep 20
az storage container create --name tfstate --account-name "$TFSTATE_SA" --auth-mode login -o none

echo "==> Configuring GitHub Environment '${TF_ENVIRONMENT}' on '${REPO_FULL}'..."
gh api -X PUT "repos/${REPO_FULL}/environments/${TF_ENVIRONMENT}" >/dev/null

gh secret set AZURE_CLIENT_ID        --env "$TF_ENVIRONMENT" --repo "$REPO_FULL" --body "$CLIENT_ID"
gh secret set AZURE_TENANT_ID        --env "$TF_ENVIRONMENT" --repo "$REPO_FULL" --body "$TENANT_ID"
gh secret set AZURE_SUBSCRIPTION_ID  --env "$TF_ENVIRONMENT" --repo "$REPO_FULL" --body "$SUBSCRIPTION_ID"
gh secret set TFSTATE_STORAGE_ACCOUNT --env "$TF_ENVIRONMENT" --repo "$REPO_FULL" --body "$TFSTATE_SA"
gh secret set HOME_IP_CIDR           --env "$TF_ENVIRONMENT" --repo "$REPO_FULL" --body "$HOME_IP_CIDR"
gh secret set SSH_PUBLIC_KEY         --env "$TF_ENVIRONMENT" --repo "$REPO_FULL" --body "$SSH_PUBLIC_KEY"

gh variable set TF_UNIQUE_SUFFIX     --env "$TF_ENVIRONMENT" --repo "$REPO_FULL" --body "$TF_UNIQUE_SUFFIX"
gh variable set TF_PROJECT           --env "$TF_ENVIRONMENT" --repo "$REPO_FULL" --body "$TF_PROJECT"
gh variable set TF_LOCATION          --env "$TF_ENVIRONMENT" --repo "$REPO_FULL" --body "$TF_LOCATION"

CONFIG_DIR="$(cd "$(dirname "${BASH_SOURCE[0]}")/../config" && pwd)"
if [[ ! -f "${CONFIG_DIR}/backend.hcl" ]]; then
  cat > "${CONFIG_DIR}/backend.hcl" <<EOF
resource_group_name  = "${TFSTATE_RG}"
storage_account_name = "${TFSTATE_SA}"
container_name       = "tfstate"
use_azuread_auth     = true
EOF
fi

if [[ ! -f "${CONFIG_DIR}/common.tfvars" ]]; then
  cat > "${CONFIG_DIR}/common.tfvars" <<EOF
subscription_id = "${SUBSCRIPTION_ID}"
location        = "${TF_LOCATION}"
project         = "${TF_PROJECT}"
environment     = "${TF_ENVIRONMENT}"
unique_suffix   = "${TF_UNIQUE_SUFFIX}"
tags            = {}
EOF
fi

if [[ ! -f "${CONFIG_DIR}/10-network.tfvars" ]]; then
  cat > "${CONFIG_DIR}/10-network.tfvars" <<EOF
home_ip_cidr     = "${HOME_IP_CIDR}"
app_allowed_cidr = "*"
EOF
fi

echo "==> Bootstrap complete! Trigger 'CD - Infrastructure (Terraform)' -> apply (all) in GitHub Actions."
