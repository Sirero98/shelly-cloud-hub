#!/usr/bin/env bash
set -euo pipefail

# MQTT simulator to demo ShellyCloudHub without physical Shelly hardware.
# Requires `infra/docker-compose.yml` to be running.

SCRIPT_DIR="$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd)"
ENV_FILE="${SCRIPT_DIR}/.env"

if [[ -f "$ENV_FILE" ]]; then
  # shellcheck disable=SC1090
  source "$ENV_FILE"
fi

MQTT_USER="${MQTT_USER:-shellyuser}"
MQTT_PASS="${MQTT_PASS:-ChangeThisPassword123}"
API_URL="${API_URL:-http://localhost:${APP_PORT:-8080}}"

GEN1_ID="shellyplug-s-AABBCCDDEEFF"
GEN2_ID="shellyplusplugs-112233445566"

echo "1) Registering demo devices at ${API_URL}..."
curl -s -o /dev/null -X POST "${API_URL}/api/devices" \
  -H "Content-Type: application/json" \
  -d "{\"deviceId\":\"${GEN1_ID}\",\"name\":\"Demo Living Room (Gen1)\",\"generation\":\"Gen1\",\"channelCount\":1}"

curl -s -o /dev/null -X POST "${API_URL}/api/devices" \
  -H "Content-Type: application/json" \
  -d "{\"deviceId\":\"${GEN2_ID}\",\"name\":\"Demo Office (Gen2+)\",\"generation\":\"Gen2Plus\",\"channelCount\":1}"

pub() {
  docker exec shelly-mosquitto mosquitto_pub -h localhost -u "$MQTT_USER" -P "$MQTT_PASS" -t "$1" -m "$2"
}

echo "2) Publishing simulated telemetry (Ctrl+C to stop)..."
step=0
while true; do
  if (( step % 2 == 0 )); then
    relay="on"
    gen2_out="true"
    watts="64.50"
    gen2_watts="112.8"
  else
    relay="off"
    gen2_out="false"
    watts="0.00"
    gen2_watts="0.0"
  fi

  energy=$(( (step + 1) * 30 ))
  gen2_energy=$(awk "BEGIN {printf \"%.2f\", (${step} + 1) * 1.8}")

  # Gen1
  pub "shellies/${GEN1_ID}/online" "true"
  pub "shellies/${GEN1_ID}/relay/0" "$relay"
  pub "shellies/${GEN1_ID}/relay/0/power" "$watts"
  pub "shellies/${GEN1_ID}/relay/0/energy" "$energy"
  pub "shellies/${GEN1_ID}/temperature" "33.4"

  # Gen2Plus
  pub "${GEN2_ID}/online" "true"
  pub "${GEN2_ID}/status/switch:0" "{\"id\":0,\"output\":${gen2_out},\"apower\":${gen2_watts},\"aenergy\":{\"total\":${gen2_energy}},\"temperature\":{\"tC\":36.1}}"

  echo "  -> Cycle ${step}: Gen1=${relay} (${watts}W), Gen2=${gen2_out} (${gen2_watts}W)"
  step=$((step + 1))
  sleep 4
done
