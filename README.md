# ⚡ ShellyCloudHub

![.NET 10](https://img.shields.io/badge/.NET-10.0-512BD4?logo=dotnet)
![SignalR](https://img.shields.io/badge/SignalR-Real--Time-0078D4)
![MQTT](https://img.shields.io/badge/MQTT-Mosquitto-3C5280?logo=eclipsemosquitto)
![Docker](https://img.shields.io/badge/Docker-Compose-2496ED?logo=docker)
![License](https://img.shields.io/badge/License-MIT-green)

Self-hosted IoT hub built with **.NET 10** to discover, monitor, and control multiple **Shelly (Gen1 & Gen2/Gen3)** devices in real time over **MQTT** and **SignalR**, without relying on the manufacturer's cloud.

---

## Architecture

```mermaid
flowchart LR
    S1["🔌 Shelly Gen1<br/>(Plug S, Shelly 1...)"] -- "MQTT (TCP 1883)" --> B["🦟 Mosquitto Broker<br/>(Auth + Persistence)"]
    S2["⚡ Shelly Gen2 / Gen3<br/>(Plus, Pro, Mini...)"] -- "MQTT JSON RPC" --> B
    B <--> W["⚙️ ShellyMqttWorker<br/>(.NET 10 BackgroundService)"]
    W --> R["🧠 ShellyRegistryService<br/>(IShellyProtocolAdapter)"]
    R --> D[("📄 devices.json")]
    R -- "IHubContext" --> H["📡 SignalR Hub<br/>(/hubs/shelly)"]
    H <-- "WebSockets" --> UI["🌐 Web Dashboard<br/>(HTML / CSS / JS)"]
```

---

## Key Features

- **Multi-device & multi-generation:** Supports **Gen1** (`shellies/<id>/...`) and **Gen2/Gen3 Plus/Pro** (`<prefix>/status/switch:<ch>` JSON) devices side by side, including multi-channel relays.
- **Bidirectional real-time UI (SignalR):** Physical button presses and remote commands update every connected browser immediately over WebSockets without page reloads.
- **Change origin tracking (`Manual` vs `Remote`):** Distinguishes whether the latest relay state change came from the API/dashboard or someone pressing the physical button on the device.
- **Hot device management from the UI:** Guided onboarding modal with model presets, live MQTT topic preview, inline editing (`DeviceId`, display name, custom MQTT prefix), global status refresh, and emergency all-off.
- **Real hardware telemetry:** Instantaneous power (`W`), internal device temperature (`°C`), overtemperature alerts, and cumulative energy (converting Gen1 `Wmin → Wh`).
- **Cloud-ready security:** Authenticated Mosquitto broker with outbound device-to-cloud MQTT connections—no VPN or port forwarding required on the local network.

---

## Architectural Decisions

| Decision | Rationale |
|---|---|
| **Adapter Pattern (`IShellyProtocolAdapter`)** | Decouples generation-specific MQTT dialects (`ShellyGen1Adapter` & `ShellyGen2Adapter`) from core state, SignalR, and HTTP endpoints. |
| **Immutable State (`record` + `Lock`)** | MQTT callbacks and SignalR JSON serialization execute concurrently across threads; creating immutable snapshots with `with` eliminates race conditions. |
| **`BackgroundService` + `IHubContext`** | Maintains a single persistent, auto-reconnecting MQTT client shared between incoming telemetry subscriptions and outgoing HTTP relay commands. |
| **Isolated Storage (`DeviceConfigStore`)** | Separates `devices.json` persistence from business logic, making future migration to EF Core (SQLite / PostgreSQL) a drop-in swap. |

---

## Project Structure

```text
shelly-cloud-hub/
├── infra/
│   ├── docker-compose.yml           # Authenticated Mosquitto + .NET 10 API
│   ├── mosquitto/                   # Broker config & password entrypoint
│   ├── simulate-shelly.sh           # MQTT simulator for hardware-free demos
│   └── DEPLOY_AZURE_TEST.md         # Quick Azure VM deployment guide
├── src/ShellyCloudHub.Api/
│   ├── Endpoints/                   # Minimal API (/api/devices)
│   ├── Hubs/                        # SignalR Hub (/hubs/shelly)
│   ├── Models/                      # DTOs & immutable state records
│   ├── Protocols/                   # IShellyProtocolAdapter (Gen1 & Gen2Plus)
│   ├── Services/                    # DeviceConfigStore & ShellyRegistryService
│   ├── Workers/                     # ShellyMqttWorker (MQTTnet v5)
│   └── wwwroot/                     # Real-time dashboard & onboarding modal
└── tests/ShellyCloudHub.Api.Tests/  # xUnit unit tests
```

---

## Quick Start (Docker Compose)

1. Configure MQTT broker credentials:
   ```bash
   cp infra/.env.example infra/.env
   # Edit infra/.env and set a strong MQTT_PASS
   ```
2. Start Mosquitto and the `.NET 10` API:
   ```bash
   docker compose -f infra/docker-compose.yml --env-file infra/.env up -d --build
   ```
3. Open **`http://localhost:8080`** in your browser.

### Demo Mode Without Physical Hardware
Want to see the real-time dashboard in action without physical Shelly devices? Run the included MQTT simulator while Docker Compose is up:

```bash
chmod +x infra/simulate-shelly.sh
./infra/simulate-shelly.sh
```

The script registers two demo devices (one Gen1, one Gen2+) and streams simulated MQTT telemetry so you can watch the cards, power metrics, and SignalR updates live.

---

## Local Development & Tests

Prerequisites: **.NET 10 SDK** and Docker (for a local Mosquitto broker).

```bash
dotnet restore
dotnet build
dotnet test
```

Run the API locally:
```bash
dotnet run --project src/ShellyCloudHub.Api
```

---

## Roadmap

- [ ] Infrastructure as Code with **Terraform** + CI/CD pipelines with **GitHub Actions** to Azure.
- [ ] Persistent event log and energy usage sessions with **EF Core + SQLite/PostgreSQL**.
- [ ] API/SignalR authentication and automatic HTTPS reverse proxy (Caddy).

---

## License

Distributed under the [MIT License](LICENSE).
