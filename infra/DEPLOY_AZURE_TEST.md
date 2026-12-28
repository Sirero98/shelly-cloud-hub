# Ad-Hoc Azure CLI Sandbox Runbook (Imperative Smoke Test)

> [!NOTE]
> This document is an **ad-hoc imperative Azure CLI (`az`) runbook** for spinning up an isolated, disposable smoke-test VM (`rg-shelly-test`) in minutes without Terraform state.
> **Primary Platform Architecture:** Production infrastructure and passwordless deployments are managed declaratively via multi-stack Terraform in **[`infra/terraform/README.md`](terraform/README.md)** and automated through **[`.github/workflows/cd-infra.yml`](../.github/workflows/cd-infra.yml)** and **[`.github/workflows/cd-app.yml`](../.github/workflows/cd-app.yml)**.

Step-by-step guide to spin up **ShellyCloudHub** (authenticated Mosquitto + .NET 10 API + SignalR) on a temporary Azure Ubuntu VM (`rg-shelly-test`) and tear everything down cleanly when done.

---

## 1. Check Azure CLI & Get Your Public Home IP

Restricting MQTT port `1883` to your home IP ensures only your devices can connect to the broker:

```bash
az account show --output table
HOME_IP=$(curl -s https://ifconfig.me)
echo "Your public IP: $HOME_IP"
```

---

## 2. Create Resource Group & Ubuntu VM

```bash
az group create --name rg-shelly-test --location spaincentral

VM_IP=$(az vm create \
  --resource-group rg-shelly-test \
  --name vm-shelly-test \
  --image Ubuntu2404 \
  --size Standard_B2s \
  --admin-username azureuser \
  --generate-ssh-keys \
  --public-ip-sku Standard \
  --query publicIpAddress -o tsv)

echo "Azure VM public IP: $VM_IP"
```

---

## 3. Configure Azure NSG Firewall Rules

* Port **8080**: Web UI & SignalR access.
* Port **1883**: MQTT broker **restricted to your home IP** (`$HOME_IP/32`).

```bash
NSG_NAME=$(az network nsg list -g rg-shelly-test --query "[0].name" -o tsv)

az network nsg rule create \
  --resource-group rg-shelly-test \
  --nsg-name "$NSG_NAME" \
  --name Allow-App-8080 \
  --priority 1010 \
  --protocol Tcp \
  --destination-port-ranges 8080 \
  --access Allow

az network nsg rule create \
  --resource-group rg-shelly-test \
  --nsg-name "$NSG_NAME" \
  --name Allow-MQTT-HomeOnly \
  --priority 1020 \
  --protocol Tcp \
  --source-address-prefixes "${HOME_IP}/32" \
  --destination-port-ranges 1883 \
  --access Allow
```

---

## 4. Install Docker & Deploy the Stack

### 4.1 Install Docker on the VM

```bash
ssh -o StrictHostKeyChecking=accept-new azureuser@"$VM_IP" "curl -fsSL https://get.docker.com | sudo sh && sudo usermod -aG docker azureuser"
```

### 4.2 Upload the Repository

```bash
rsync -avz \
  --exclude 'bin' \
  --exclude 'obj' \
  --exclude '.git' \
  --exclude 'devices.json' \
  --exclude 'infra/data' \
  --exclude 'infra/.env' \
  ~/shelly-cloud-hub/ azureuser@"$VM_IP":~/shelly-cloud-hub/
```

### 4.3 Configure MQTT Credentials & Start Containers

```bash
ssh azureuser@"$VM_IP"
cd ~/shelly-cloud-hub
cp infra/.env.example infra/.env
nano infra/.env   # Set a strong MQTT_PASS

docker compose -f infra/docker-compose.yml --env-file infra/.env up -d --build
```

---

## 5. Point Your Shelly Devices to Azure

1. Open each Shelly's local web UI (`http://<SHELLY_IP>`):
   * Go to **Internet & Security → Advanced - Developer Settings**.
   * **Server:** `<VM_IP>:1883`
   * **Username:** `MQTT_USER` from `infra/.env`
   * **Password:** `MQTT_PASS` from `infra/.env`
   * Click **Save**.
2. Open **`http://<VM_IP>:8080`** from your phone (Wi-Fi or 4G) or browser.
3. Click **`+ New Shelly`** and register your devices (`Gen1` or `Gen2Plus`).

---

## 6. Clean Teardown

Delete the entire resource group to avoid ongoing charges:

```bash
az group delete --name rg-shelly-test --yes --no-wait
```
