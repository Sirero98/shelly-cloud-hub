# ShellyCloudHub — Azure IoT Platform & Passwordless DevSecOps Pipeline

[![CI](https://github.com/Sirero98/shelly-cloud-hub/actions/workflows/ci.yml/badge.svg)](.github/workflows/ci.yml)
[![CD App](https://github.com/Sirero98/shelly-cloud-hub/actions/workflows/cd-app.yml/badge.svg)](.github/workflows/cd-app.yml)
[![CD Infra](https://img.shields.io/badge/CD_Infra-Terraform_OIDC-844FBA?logo=githubactions&logoColor=white)](.github/workflows/cd-infra.yml)
![Terraform](https://img.shields.io/badge/Terraform-%3E%3D1.13-844FBA?logo=terraform&logoColor=white)
![Azure](https://img.shields.io/badge/Azure-OIDC%20%7C%20Key%20Vault%20%7C%20NSG-0078D4?logo=microsoftazure&logoColor=white)
![.NET 10](https://img.shields.io/badge/.NET-10.0-512BD4?logo=dotnet&logoColor=white)
![Docker](https://img.shields.io/badge/Docker-GHCR%20%7C%20Non--Root-2496ED?logo=docker&logoColor=white)
![License](https://img.shields.io/badge/License-MIT-green)

Self-hosted cloud platform and real-time `.NET 10` IoT telemetry hub for physical **Shelly (Gen1 & Gen2/Gen3)** hardware over **MQTT** and **SignalR**—provisioned on **Microsoft Azure** with **multi-stack Terraform (`>= 1.13`)**, **zero-secret `.tfstate`**, **OIDC Workload Identity Federation**, and **Zero-SSH container delivery**.

[**Terraform & IaC Deep Dive ->**](infra/terraform/README.md) · [**CI/CD Workflows ->**](.github/workflows/) · [**Hardened Dockerfile ->**](src/ShellyCloudHub.Api/Dockerfile) · [**Local Quickstart ->**](#local-quickstart-no-hardware-required)

---

## Platform & DevSecOps Proof Matrix

Every architectural claim maps directly to verifiable source in this repository:

| Engineering Domain | Implementation | Proof in Repository |
| :--- | :--- | :--- |
| **Layered IaC & Remote State** | 3 lifecycle-isolated stacks (`00-foundation` -> `10-network` -> `20-compute`), Entra ID Blob state locking (`use_azuread_auth = true`), multi-OS provider locks, 1-command fork bootstrap | [`infra/terraform/`](infra/terraform/README.md) · [`scripts/tf.sh`](infra/terraform/scripts/tf.sh) · [`scripts/bootstrap-azure.sh`](infra/terraform/scripts/bootstrap-azure.sh) |
| **Zero-Secret Terraform State** | `ephemeral "random_password"` (32 chars) paired with write-only `value_wo` (`value_wo_version = 1`) into RBAC Key Vault—`mqtt-pass` never enters `.tfstate` | [`00-foundation/keyvault.tf`](infra/terraform/stacks/00-foundation/keyvault.tf) |
| **100% Passwordless Auth** | GitHub Actions OIDC pinned to immutable `@owner_id/@repo_id` subject claims; VM fetches `mqtt-pass` at runtime over Azure IMDS (`169.254.169.254`) via System-Assigned Managed Identity | [`.github/workflows/cd-infra.yml`](.github/workflows/cd-infra.yml) · [`20-compute/cloud-init.yaml`](infra/terraform/stacks/20-compute/cloud-init.yaml) |
| **Zero-SSH Application Delivery** | Immutable `:sha-<commit>` images pushed to GHCR and rolled out over Azure ARM control plane (`az vm run-command invoke`) while TCP `22` & `1883` stay locked to `/32` home IP | [`.github/workflows/cd-app.yml`](.github/workflows/cd-app.yml) · [`10-network/nsg.tf`](infra/terraform/stacks/10-network/nsg.tf) |
| **Cloud-Native Container Runtime** | Non-root `USER $APP_UID` runtime, `/dev/tcp` readiness probe (zero `curl`/`wget` packages), `/health/live` vs `/health/ready` MQTT session check, graceful `SIGTERM` MQTT `DISCONNECT` | [`Dockerfile`](src/ShellyCloudHub.Api/Dockerfile) · [`Program.cs`](src/ShellyCloudHub.Api/Program.cs) · [`ShellyMqttWorker.cs`](src/ShellyCloudHub.Api/Workers/ShellyMqttWorker.cs) |

---

## End-to-End Cloud & Runtime Architecture

```mermaid
flowchart LR
    subgraph Edge ["Physical & Simulated Edge"]
        Plug["Shelly Plug S (Physical Gen1/Gen2+)"]
        Sim["simulate-shelly.sh (Telemetry Simulator)"]
        Browser["Operator Browser (Web UI)"]
    end

    subgraph Control ["GitHub Actions & Azure Control Plane"]
        GHA["GitHub Actions (Immutable OIDC sub)"]
        GHCR["GHCR Registry (:sha-commit)"]
        TFState["Azure Blob Storage (.tfstate via Entra ID)"]
        ARM["Azure ARM (RunCommand Control Plane)"]
    end

    subgraph Azure ["Azure VNet (10.0.0.0/16) & Security Core"]
        KV["Azure Key Vault (RBAC + value_wo Secret)"]
        NSG["Subnet NSG (22 & 1883: Home /32 | 8080: Web)"]

        subgraph VM ["Ubuntu 24.04 VM (Standard_B2s + System Managed Identity)"]
            IMDS["fetch-mqtt-env.sh (IMDS 169.254.169.254 -> chmod 600 .env)"]
            Broker["Eclipse Mosquitto 2 (TCP 1883 Auth)"]
            API["ShellyCloudHub.Api (.NET 10 Non-Root + SignalR 8080)"]
        end
    end

    Plug -->|"MQTT (TCP 1883)"| NSG
    Sim -->|"MQTT (TCP 1883)"| NSG
    Browser -->|"HTTP & WebSockets (TCP 8080)"| NSG
    NSG --> Broker
    NSG --> API
    Broker <-->|"ShellyMqttWorker (/health/ready + SIGTERM)"| API

    GHA -->|"1. Push :sha Image"| GHCR
    GHA -->|"2. Lock & Apply"| TFState
    GHA -->|"3. Write-Only Secret"| KV
    GHA -->|"4. Zero-SSH Rollout"| ARM
    ARM -->|"RunShellScript"| VM
    IMDS -->|"Key Vault Secrets User"| KV
    VM -->|"Pull + trap logout"| GHCR
```

---

## Key Architecture Trade-Offs

| Decision Area | Chosen Approach | Alternatives Considered | Engineering Rationale |
| :--- | :--- | :--- | :--- |
| **Compute & Protocol Ingress** | `Standard_B2s` Linux VM + Docker Compose | Azure Container Apps (ACA), AKS | Physical Shelly Gen1 hardware requires raw **TCP `1883` MQTT** alongside **HTTP/WebSockets `8080` (SignalR)**. ACA consumption ingress is HTTP/gRPC-centric (raw TCP requires custom VNet/Load Balancer plumbing that removes simplicity/scale-to-zero benefits), and AKS adds ~$70+/mo baseline overhead. VM + `/32` NSG gives deterministic L4 filtering and `$0` standby via ephemeral teardown. |
| **State & Lifecycle Topology** | 3 decoupled Terraform stacks (`00`, `10`, `20`) linked via `data` lookups | Single monolithic `.tfstate` | Allows destroying `20-compute` when idle—eliminating VM billing—without rotating Key Vault secrets (`00-foundation`) or losing the static IP/FQDN (`10-network`) programmed into physical IoT devices. |
| **Delivery Transport** | Azure ARM `az vm run-command invoke` + GHCR | Direct SSH from GitHub-hosted runners | Avoids exposing TCP `22` to `0.0.0.0/0` (or dynamic GitHub IP ranges) and eliminates storing SSH private keys in CI secrets. Execution is authorized through Entra ID RBAC and verified via a `DEPLOY_SUCCESS` sentinel. |
| **Container Probes & Surface** | Non-root `$APP_UID` + Bash `/dev/tcp` against `/health/ready` | Installing `curl`/`wget`; single `/health` endpoint | Preserves the minimal `mcr.microsoft.com/dotnet/aspnet:10.0` attack surface while ensuring [`docker-compose.yml`](infra/docker-compose.yml) only marks the API healthy when `ShellyMqttWorker` holds an active broker connection. |

---

## CI/CD Pipelines & Operational Guardrails

| Workflow | Trigger | Permissions | Concurrency | Key Guardrails |
| :--- | :--- | :--- | :--- | :--- |
| [**`ci.yml`**](.github/workflows/ci.yml) | `push` / `pull_request` (`main`) | `contents: read` | `cancel-in-progress: true` | **~43s across 3 parallel jobs** (Node 24 actions): `.NET 10` Release build + [12 xUnit tests](tests/ShellyCloudHub.Api.Tests/) (`--no-build`); `terraform fmt -check` + offline `init -backend=false` & `validate` across all 3 stacks; `docker compose config -q` + production image build. |
| [**`cd-infra.yml`**](.github/workflows/cd-infra.yml) | `workflow_dispatch` (`plan` \| `apply` \| `destroy`; stack `all`/`00`/`10`/`20`) | `contents: read`, `id-token: write` | `cancel-in-progress: false` | Protects remote `.tfstate` blob leases from mid-apply cancellation; skips downstream `data` plans cleanly before `00-foundation` exists; retries Key Vault RBAC propagation on fresh `apply`; enforces **reverse-DAG (`20 -> 10 -> 00`)** on `destroy`. |
| [**`cd-app.yml`**](.github/workflows/cd-app.yml) | Path-filtered `push` (`src/**`, `infra/**`) + `workflow_dispatch` | `packages: write` (build) / `id-token: write`, `packages: read` (deploy) | `cancel-in-progress: false` | Publishes `:sha-<short_sha>` + `:latest` to GHCR with OCI repository metadata; **FinOps-aware deploy** detects destroyed VM and exits `0`; injects Key Vault secrets via IMDS and cleans up GHCR credentials via `trap`. |

---

## Workload Overview: `.NET 10` MQTT-to-SignalR Hub

- **Dual-Generation Protocol Adapters ([`IShellyProtocolAdapter`](src/ShellyCloudHub.Api/Protocols/IShellyProtocolAdapter.cs)):** Normalizes legacy Gen1 topics (`shellies/<id>/relay/<ch>`, converting `Wmin -> Wh`) and Gen2/Gen3 JSON-RPC payloads (`<prefix>/status/switch:<ch>`) behind a single state contract.
- **Lock-Safe Immutable Registry ([`ShellyRegistryService`](src/ShellyCloudHub.Api/Services/ShellyRegistryService.cs)):** Uses C# `record` snapshots (`with`) synchronized via `System.Threading.Lock` across concurrent MQTT callbacks and SignalR broadcasts, tracking `Manual` (physical button) vs `Remote` (dashboard/API) state transitions.
- **Operational Readiness & Graceful Drain ([`Program.cs`](src/ShellyCloudHub.Api/Program.cs), [`ShellyMqttWorker.cs`](src/ShellyCloudHub.Api/Workers/ShellyMqttWorker.cs)):** Separates `/health/live` (HTTP process alive) from `/health/ready` (`200 OK` when connected to Mosquitto, `503` when disconnected) and transmits an explicit MQTT `DISCONNECT` packet (3s drain budget) on `SIGTERM`.
- **Hot Onboarding & Telemetry UI:** Zero-build static dashboard (`wwwroot/`) supporting live device registration/editing, custom MQTT prefixes, instantaneous power (`W`), cumulative energy (`Wh`), device temperature (`°C`), and emergency all-off—validated end-to-end with physical Shelly `SHPLG-S` hardware.

---

## Local Quickstart (No Hardware Required)

1. **Start authenticated Mosquitto and the non-root `.NET 10` API:**
   ```bash
   cp infra/.env.example infra/.env
   # Optional: edit MQTT_PASS in infra/.env
   docker compose -f infra/docker-compose.yml --env-file infra/.env up -d --build
   ```
2. **Open `http://localhost:8080` and stream simulated Gen1 + Gen2+ telemetry:**
   ```bash
   ./infra/simulate-shelly.sh
   ```
3. **Run unit tests locally (requires `.NET 10 SDK`):**
   ```bash
   dotnet test ShellyCloudHub.slnx --configuration Release
   ```

### Fork & Deploy Your Own Azure Instance (Zero YAML/HCL Edits)
Workflows dynamically resolve your fork's GHCR namespace (`ghcr.io/<owner>/<repo>`), OIDC immutable subject claims, and optional region/project overrides (`TF_LOCATION`, `TF_PROJECT`). After forking and authenticating `az login` + `gh auth login`, bootstrap remote state, Entra ID OIDC, and GitHub Environment secrets in one command:

```bash
./infra/terraform/scripts/bootstrap-azure.sh
```
See **[`infra/terraform/README.md`](infra/terraform/README.md#5-day-0-day-1--day-2-operations)** for the minimal 5-secret + 1-variable contract and manual Day-0 details.

---

## Repository Map

```text
shelly-cloud-hub/
├── .github/workflows/               # CI (~43s parallel), OIDC Terraform CD, GHCR Zero-SSH App CD
├── infra/
│   ├── terraform/                   # 3-stack Azure IaC, tf.sh wrapper & architecture deep dive
│   ├── docker-compose.yml           # Authenticated Mosquitto 2 + non-root .NET 10 API & probes
│   ├── mosquitto/                   # Broker listener config & dynamic password_file entrypoint
│   ├── simulate-shelly.sh           # Hardware-free Gen1 & Gen2+ MQTT telemetry simulator
│   └── DEPLOY_AZURE_TEST.md         # Ad-hoc imperative Azure CLI (az) smoke-test runbook
├── src/ShellyCloudHub.Api/          # .NET 10 Minimal API, SignalR Hub, MQTTnet v5 worker & Web UI
└── tests/ShellyCloudHub.Api.Tests/  # xUnit suite covering protocol adapters & state registry
```

## Documentation Index

- **[`infra/terraform/README.md`](infra/terraform/README.md)** — Layered stack DAG, OIDC & IMDS sequence diagram, RBAC/ABAC security model, FinOps lifecycle, and `tf.sh` operations.
- **[`infra/DEPLOY_AZURE_TEST.md`](infra/DEPLOY_AZURE_TEST.md)** — Disposable Azure CLI (`az`) sandbox runbook for quick manual testing and teardown.

## License

Distributed under the [MIT License](LICENSE).
