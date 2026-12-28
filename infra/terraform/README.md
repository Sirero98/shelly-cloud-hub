# Azure Infrastructure as Code & Zero-Trust Delivery (`Terraform >= 1.13`)

[<- Back to Root README](../../README.md) · [CI Workflow](../../.github/workflows/ci.yml) · [CD Infra Workflow](../../.github/workflows/cd-infra.yml) · [CD App Workflow](../../.github/workflows/cd-app.yml)

Declarative multi-stack **Terraform (`>= 1.13.0`, `azurerm ~> 5.8`, `random ~> 3.7`)** and **GitHub Actions** architecture for **ShellyCloudHub** on Microsoft Azure. Designed around three hard constraints: **zero secrets persisted in `.tfstate`**, **zero static credentials across CI/CD and runtime**, and **ephemeral FinOps compute teardown without breaking physical IoT device configuration**.

---

## 1. Layered Stack Topology & Lifecycle DAG

Stacks are decoupled across separate remote state blobs (`shellyhub/<stack>.tfstate`) and linked via read-only `data` lookups rather than monolithic state coupling:

```mermaid
flowchart TD
    TFSH["scripts/tf.sh Wrapper (common.tfvars + stack.tfvars + Entra ID Blob Backend)"]

    subgraph S00 ["Stack 00-foundation (Long-Lived Security Core)"]
        RG["azurerm_resource_group"]
        KVR["azurerm_key_vault (rbac_authorization_enabled = true)"]
        EPH["ephemeral random_password (32 chars) -> value_wo (v1)"]
        RG --> KVR --> EPH
    end

    subgraph S10 ["Stack 10-network (Medium-Lived Edge & Perimeter)"]
        VNET["azurerm_virtual_network (10.0.0.0/16) + Subnet (10.0.1.0/24)"]
        PIP["azurerm_public_ip (Standard Static + Validated Azure DNS FQDN)"]
        NSGR["azurerm_network_security_group (22 & 1883: /32 | 8080: App CIDR)"]
        VNET --> NSGR
    end

    subgraph S20 ["Stack 20-compute (Ephemeral Workload Host)"]
        NIC["azurerm_network_interface"]
        LVM["azurerm_linux_virtual_machine (Ubuntu 24.04 B2s + SystemAssigned MI)"]
        RBAC["azurerm_role_assignment (Key Vault Secrets User on 00 KV)"]
        INIT["cloud-init.yaml (Docker Engine + /usr/local/bin/fetch-mqtt-env.sh)"]
        NIC --> LVM --> RBAC
        LVM --> INIT
    end

    TFSH -->|"Apply 1st / Destroy 3rd"| S00
    S00 -->|"data.azurerm_resource_group"| S10
    TFSH -->|"Apply 2nd / Destroy 2nd"| S10
    S00 -->|"data.azurerm_key_vault"| S20
    S10 -->|"data.azurerm_subnet & data.azurerm_public_ip"| S20
    TFSH -->|"Apply 3rd / Destroy 1st (FinOps Standby)"| S20
```

### Stack Index & Source Map

| Stack | Lifecycle | Provisioned Resources | Key Source Files |
| :--- | :--- | :--- | :--- |
| [**`00-foundation`**](stacks/00-foundation/) | Long-lived | Shared Resource Group, RBAC-enabled Azure Key Vault, `Key Vault Secrets Officer` assignment for deploying identity, 32-char ephemeral `mqtt-pass` via `value_wo` | [`main.tf`](stacks/00-foundation/main.tf) · [`keyvault.tf`](stacks/00-foundation/keyvault.tf) · [`variables.tf`](stacks/00-foundation/variables.tf) · [`outputs.tf`](stacks/00-foundation/outputs.tf) |
| [**`10-network`**](stacks/10-network/) | Medium-lived | VNet (`10.0.0.0/16`), app subnet (`10.0.1.0/24`), `Standard` Static Public IP with DNS label (`<project>-<env>-<suffix>`), subnet-associated NSG (`22` & `1883` locked to CIDR-validated `/32`) | [`main.tf`](stacks/10-network/main.tf) · [`public_ip.tf`](stacks/10-network/public_ip.tf) · [`nsg.tf`](stacks/10-network/nsg.tf) · [`variables.tf`](stacks/10-network/variables.tf) |
| [**`20-compute`**](stacks/20-compute/) | Ephemeral | NIC binding subnet + static IP, Ubuntu 24.04 LTS VM (`Standard_B2s`, `Standard_LRS` OS disk, SSH key-only), `SystemAssigned` Managed Identity, `Key Vault Secrets User` assignment, `cloud-init` bootstrap | [`nic.tf`](stacks/20-compute/nic.tf) · [`vm.tf`](stacks/20-compute/vm.tf) · [`cloud-init.yaml`](stacks/20-compute/cloud-init.yaml) · [`outputs.tf`](stacks/20-compute/outputs.tf) |

---

## 2. Zero-Secret Provisioning & Zero-SSH Delivery Sequence

```mermaid
sequenceDiagram
    autonumber
    participant GHA as GitHub Actions (OIDC)
    participant Entra as Azure Entra ID & ARM
    participant State as Blob Storage (.tfstate)
    participant KV as Azure Key Vault (RBAC)
    participant GHCR as GitHub Container Registry
    participant VM as Linux VM (System MI + Docker)

    Note over GHA,KV: Phase 1 - Infrastructure Provisioning (cd-infra.yml)
    GHA->>Entra: Exchange OIDC JWT (Immutable @owner_id/@repo_id sub)
    Entra-->>GHA: Short-lived Entra ID Access Token (Zero static secrets)
    GHA->>State: Acquire Blob State Lease (use_azuread_auth = true)
    GHA->>KV: Write ephemeral random_password via value_wo (version = 1)
    Note right of State: mqtt-pass is NEVER stored in .tfstate or plan files
    GHA->>Entra: Apply 10-network (VNet, Static FQDN, /32 NSG) & 20-compute (VM + MI)
    GHA->>State: Release State Lease (protected by cancel-in-progress: false)

    Note over GHA,VM: Phase 2 - Zero-SSH Container Rollout (cd-app.yml)
    GHA->>GHCR: Build & Push non-root .NET 10 image (:sha-commit)
    GHA->>Entra: Verify VM exists (Exit 0 cleanly when destroyed for FinOps)
    GHA->>Entra: az vm run-command invoke (ARM Control Plane, Zero SSH)
    Entra->>VM: Execute RunShellScript (bash -euo pipefail)
    VM->>Entra: Request IMDS Token (169.254.169.254)
    VM->>KV: Read mqtt-pass (Key Vault Secrets User) -> chmod 600 infra/.env
    VM->>GHCR: Pull :sha-commit image + trap docker logout
    VM->>VM: docker compose up -d (Mosquitto $SYS check -> /dev/tcp /health/ready 200)
    VM-->>GHA: Emit DEPLOY_SUCCESS sentinel verified by workflow
```

---

## 3. Identity, RBAC & Perimeter Security Model

| Boundary / Principal | Mechanism | Plane | Role / Policy | Scope | Security Guarantee |
| :--- | :--- | :--- | :--- | :--- | :--- |
| **GitHub Actions CI/CD** | User-Assigned Managed Identity + OIDC (`id-token: write`) | Control & Data | `Contributor` + `Role Based Access Control Administrator` + `Storage Blob Data Contributor` | Dedicated Sub / State Storage Account | No client secrets to rotate or leak. Federated credential validates GitHub's immutable subject claim `repo:<owner>@<owner_id>/<repo>@<repo_id>:environment:dev`, preventing account/repo rename hijacking. |
| **Terraform State Backend** | Azure Blob Storage (`use_azuread_auth = true`) | Data | `Storage Blob Data Contributor` | `tfstate` Storage Account | Shared Access Keys are unused; concurrent runs queue via `cancel-in-progress: false` to prevent stranded blob leases. |
| **VM Runtime (`20-compute`)** | System-Assigned Managed Identity (`169.254.169.254` IMDS) | Data | `Key Vault Secrets User` (Read-only) | Project Key Vault | [`fetch-mqtt-env.sh`](stacks/20-compute/cloud-init.yaml) retrieves `mqtt-pass` in memory and writes `chmod 600` `infra/.env`; the VM cannot modify, delete, or administer Key Vault permissions. |
| **Network Edge (`10-network`)** | Subnet-attached NSG + SSH Pubkey Auth | Network (L4) | `TCP 22` & `TCP 1883` -> `home_ip_cidr` (`/32`); `TCP 8080` -> `app_allowed_cidr` | `snet-app` (`10.0.1.0/24`) | Mosquitto (`1883`, `allow_anonymous false`) and SSH (`22`, `disable_password_authentication = true`) drop all internet traffic outside the CIDR-validated `/32` home IP. |

> [!NOTE]
> **Enterprise Shared-Subscription Adaptation (Landing Zone vs Pre-Provisioned RG + ABAC):**
> In a dedicated sandbox/Landing Zone subscription, `00-foundation` creates `azurerm_resource_group` directly. In multi-tenant corporate subscriptions where CI pipelines must not hold subscription-level roles, replace `azurerm_resource_group` in [`00-foundation/main.tf`](stacks/00-foundation/main.tf) with `data "azurerm_resource_group"` targeting a pre-provisioned empty RG (`$0/mo`), scope `Contributor` and `Role Based Access Control Administrator` strictly to that RG, and attach an **Azure ABAC condition** restricting assignable role IDs exclusively to `Key Vault Secrets Officer` and `Key Vault Secrets User`.

---

## 4. FinOps Lifecycle & Cost Profile

| Mode | Active Azure Footprint | Approx. Cost | How to Transition |
| :--- | :--- | :--- | :--- |
| **Active Lab** (`00` + `10` + `20`) | `Standard_B2s` VM (`Standard_LRS` disk) + `Standard` Static IP + Key Vault + State Blob | ~$0.05 / hour (~$36–$40/mo if left running 24/7) | [`cd-infra.yml`](../../.github/workflows/cd-infra.yml) -> `apply` (`all`), followed by [`cd-app.yml`](../../.github/workflows/cd-app.yml) |
| **Warm Standby** (`00` + `10` only) | Resource Group + Key Vault + Static Public IP/FQDN (VM destroyed) | ~$3.60 / month | `./scripts/tf.sh 20-compute destroy` (or `cd-infra.yml` -> `destroy` on `20-compute`). Preserves physical Shelly DNS/IP & `mqtt-pass`. |
| **Zero-Footprint Standby** (`destroy` `all`) | Bootstrap `tfstate` Blob Storage + OIDC Managed Identity only | **~$0.02 / month** | `cd-infra.yml` -> `destroy` (`all`), executing reverse-DAG `20 -> 10 -> 00`. Code pushes still build & publish GHCR images cleanly. |

---

## 5. Day-0, Day-1 & Day-2 Operations

### Day-0: 1-Command Fork & Environment Bootstrap ([`scripts/bootstrap-azure.sh`](scripts/bootstrap-azure.sh))
Every workflow is **zero-edit fork-portable**: [`cd-app.yml`](../../.github/workflows/cd-app.yml) resolves `ghcr.io/${GITHUB_REPOSITORY,,}` dynamically, and [`cd-infra.yml`](../../.github/workflows/cd-infra.yml) reads optional `TF_LOCATION` (any Azure region), `TF_PROJECT`, and `TF_ENVIRONMENT` variables with opinionated defaults (`westeurope`, `shellyhub`, `dev`).

Run the idempotent bootstrap script once (requires authenticated `az` and `gh` CLIs) to auto-detect your fork's immutable OIDC subject claim, provision the state Storage Account + OIDC Managed Identity, and populate your GitHub `dev` Environment:

```bash
./infra/terraform/scripts/bootstrap-azure.sh
```

#### Minimal GitHub Environment (`dev`) Contract (5 Secrets + 1 Variable)

| Setting | Kind | Purpose |
| :--- | :--- | :--- |
| `AZURE_CLIENT_ID` / `AZURE_TENANT_ID` / `AZURE_SUBSCRIPTION_ID` | Secret *(masked in public logs)* | Passwordless Entra ID OIDC federation triad (no client secret) |
| `HOME_IP_CIDR` | Secret *(masked in public logs)* | `/32` allowlist locking down NSG ports `22` (SSH) and `1883` (MQTT) |
| `SSH_PUBLIC_KEY` | Secret | Administrator `.pub` key injected into password-disabled Ubuntu VM |
| `TF_UNIQUE_SUFFIX` | Variable | 3–6 char lowercase alphanumeric suffix for Key Vault, DNS label & default `st<project>tf<suffix>` state storage *(optional `TFSTATE_STORAGE_ACCOUNT` secret overrides custom state account names; optional `TF_LOCATION`, `TF_PROJECT`, `TF_ENVIRONMENT` variables override defaults)* |

### Day-1: Local Provisioning via [`scripts/tf.sh`](scripts/tf.sh)
[`scripts/tf.sh`](scripts/tf.sh) automatically injects `config/backend.hcl` (with per-stack `key=shellyhub/<stack>.tfstate`), `config/common.tfvars`, and optional stack-specific `config/<stack>.tfvars`:

```bash
cd infra/terraform
cp config/backend.hcl.example config/backend.hcl
cp config/common.tfvars.example config/common.tfvars
cp config/10-network.tfvars.example config/10-network.tfvars
# Optional overrides for VM size / SSH key path:
# cp config/20-compute.tfvars.example config/20-compute.tfvars

./scripts/tf.sh 00-foundation init && ./scripts/tf.sh 00-foundation apply
./scripts/tf.sh 10-network init    && ./scripts/tf.sh 10-network apply
./scripts/tf.sh 20-compute init    && ./scripts/tf.sh 20-compute apply
```

### Offline Validation & Multi-Platform Lockfiles
Validate formatting and provider schemas across all stacks without Azure credentials (identical to [`ci.yml`](../../.github/workflows/ci.yml)):

```bash
cd infra/terraform
terraform fmt -check -diff -recursive

for stack in 00-foundation 10-network 20-compute; do
  ./scripts/tf.sh "$stack" init -backend=false
  ./scripts/tf.sh "$stack" validate
done
```

When upgrading providers, refresh cryptographic `h1:` hashes for macOS, Linux CI runners, and Windows:
```bash
for stack in 00-foundation 10-network 20-compute; do
  ./scripts/tf.sh "$stack" providers lock \
    -platform=darwin_arm64 -platform=linux_amd64 -platform=windows_amd64
done
```

### Day-2: Declarative Write-Only Secret Rotation & Teardown
- **Rotate `mqtt-pass` without exposing secrets in state:** Increment `value_wo_version` (e.g., `1` -> `2`) in [`stacks/00-foundation/keyvault.tf`](stacks/00-foundation/keyvault.tf), apply `00-foundation`, and trigger [`cd-app.yml`](../../.github/workflows/cd-app.yml) so the VM refreshes `infra/.env` from Key Vault via IMDS and restarts containers.
- **Full reverse-order teardown:**
  ```bash
  ./scripts/tf.sh 20-compute destroy
  ./scripts/tf.sh 10-network destroy
  ./scripts/tf.sh 00-foundation destroy
  ```
