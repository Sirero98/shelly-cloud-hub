#!/usr/bin/env bash
# Terraform wrapper for the project stacks.
# Usage:   ./scripts/tf.sh <stack> <command> [args...]
# Example: ./scripts/tf.sh 00-foundation init
#          ./scripts/tf.sh 10-network plan
#          ./scripts/tf.sh 20-compute apply
set -euo pipefail

if ! command -v terraform >/dev/null 2>&1; then
  echo "Error: 'terraform' CLI is not installed or not in PATH." >&2
  exit 1
fi

if [[ $# -lt 2 ]]; then
  echo "Usage: $0 <stack> <command> [extra args...]" >&2
  echo "Example: $0 10-network plan" >&2
  exit 1
fi

STACK="$1"
COMMAND="$2"
shift 2

ROOT_DIR="$(cd "$(dirname "${BASH_SOURCE[0]}")/.." && pwd)"
STACK_DIR="${ROOT_DIR}/stacks/${STACK}"

if [[ ! -d "${STACK_DIR}" ]]; then
  AVAILABLE_STACKS="$(cd "${ROOT_DIR}/stacks" && echo *)"
  echo "Error: stack '${STACK}' does not exist." >&2
  echo "Available stacks: ${AVAILABLE_STACKS}" >&2
  exit 1
fi

cd "${STACK_DIR}"

CONFIG_DIR="${ROOT_DIR}/config"
COMMON_VARS="${CONFIG_DIR}/common.tfvars"
STACK_VARS="${CONFIG_DIR}/${STACK}.tfvars"
BACKEND_CONFIG="${CONFIG_DIR}/backend.hcl"
BACKEND_KEY="${TF_PROJECT:-shellyhub}/${STACK}.tfstate"

case "${COMMAND}" in
  init)
    if [[ " $* " == *" -backend=false "* ]]; then
      echo ">> terraform init on ${STACK} (backend disabled)"
      terraform init "$@"
    elif [[ -f "${BACKEND_CONFIG}" ]]; then
      echo ">> terraform init on ${STACK} (remote backend, key=${BACKEND_KEY})"
      terraform init \
        -backend-config="${BACKEND_CONFIG}" \
        -backend-config="key=${BACKEND_KEY}" \
        "$@"
    else
      echo "Error: missing '${BACKEND_CONFIG}'." >&2
      echo "Copy 'config/backend.hcl.example' to 'config/backend.hcl' (or pass '-backend=false' for offline validation)." >&2
      exit 1
    fi
    ;;
  plan|apply|destroy|console|import)
    if [[ ! -f "${COMMON_VARS}" ]]; then
      echo "Error: missing '${COMMON_VARS}'." >&2
      echo "Copy 'config/common.tfvars.example' to 'config/common.tfvars' and fill in your values." >&2
      exit 1
    fi
    VAR_ARGS=(-var-file="${COMMON_VARS}")
    if [[ -f "${STACK_VARS}" ]]; then
      VAR_ARGS+=(-var-file="${STACK_VARS}")
    fi
    echo ">> terraform ${COMMAND} on ${STACK}"
    terraform "${COMMAND}" "${VAR_ARGS[@]}" "$@"
    ;;
  *)
    terraform "${COMMAND}" "$@"
    ;;
esac