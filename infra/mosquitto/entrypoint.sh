#!/bin/sh
set -eu

if [ -z "${MQTT_USER:-}" ] || [ -z "${MQTT_PASS:-}" ]; then
  echo "ERROR: MQTT_USER and MQTT_PASS are required." >&2
  exit 1
fi

PASSWD_FILE="/mosquitto/config/passwd"

mosquitto_passwd -c -b "$PASSWD_FILE" "$MQTT_USER" "$MQTT_PASS"
chown mosquitto:mosquitto "$PASSWD_FILE"
chmod 0600 "$PASSWD_FILE"

exec /usr/sbin/mosquitto -c /mosquitto/config/mosquitto.conf
