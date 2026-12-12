const PRESETS = {
    plug_gen1: {
        namePlaceholder: "e.g. Living Room Plug",
        idPlaceholder: "shellyplug-s-AABBCCDDEEFF",
        generation: "Gen1",
        channels: 1
    },
    plus_gen2: {
        namePlaceholder: "e.g. Kitchen Plus Plug",
        idPlaceholder: "shellyplusplugs-112233445566",
        generation: "Gen2Plus",
        channels: 1
    },
    dual_gen2: {
        namePlaceholder: "e.g. Dual Relay / Blinds",
        idPlaceholder: "shellyplus2pm-112233445566",
        generation: "Gen2Plus",
        channels: 2
    },
    pro4_gen2: {
        namePlaceholder: "e.g. Valve Panel",
        idPlaceholder: "shellypro4pm-112233445566",
        generation: "Gen2Plus",
        channels: 4
    }
};

const COMMAND_TIMEOUT_MS = 6000;

const devicesMap = new Map();
const pendingToggles = new Map(); // key: `${deviceId}:${channel}` -> { expectedIsOn, deviceName, timerId }

let selectedGeneration = "Gen1";
let selectedChannels = 1;
let editingDeviceId = null;

// DOM refs
const modalBackdrop = document.getElementById("modal-backdrop");
const modalTitle = document.getElementById("modal-title");
const modalSubtitle = document.getElementById("modal-subtitle");
const presetsSection = document.getElementById("presets-section");
const formEl = document.getElementById("device-form");
const nameInput = document.getElementById("f-name");
const idInput = document.getElementById("f-id");
const idHint = document.getElementById("f-id-hint");
const prefixInput = document.getElementById("f-prefix");
const advancedDetails = document.getElementById("advanced-details");
const channelDisplay = document.getElementById("channel-count-display");
const btnMinus = document.getElementById("btn-ch-minus");
const btnPlus = document.getElementById("btn-ch-plus");
const formErrorEl = document.getElementById("form-error");
const submitBtn = document.getElementById("btn-submit-device");

// SignalR Setup
const connection = new signalR.HubConnectionBuilder()
    .withUrl("/hubs/shelly")
    .withAutomaticReconnect()
    .build();

connection.on("DevicesList", (list) => {
    devicesMap.clear();
    for (const d of list) {
        devicesMap.set(d.deviceId, d);
    }
    render();
});

connection.on("DeviceUpdated", (device) => {
    devicesMap.set(device.deviceId, device);
    resolvePendingTogglesForDevice(device);
    render();
});

connection.onreconnecting(() => setConnectionStatus("warning", "Reconnecting to SignalR..."));
connection.onreconnected(() => setConnectionStatus("connected", "Connected in real time (SignalR)"));
connection.onclose(() => setConnectionStatus("error", "Disconnected from server"));

connection.start()
    .then(() => setConnectionStatus("connected", "Connected in real time (SignalR)"))
    .catch((err) => setConnectionStatus("error", `SignalR error: ${err.message || err}`));

function setConnectionStatus(state, text) {
    const dot = document.getElementById("conn-dot");
    const label = document.getElementById("conn-text");
    dot.className = `dot ${state}`;
    label.textContent = text;
}

function resolvePendingTogglesForDevice(device) {
    for (const ch of Object.values(device.channels || {})) {
        const key = `${device.deviceId}:${ch.channel}`;
        const pending = pendingToggles.get(key);
        if (pending && ch.isOn === pending.expectedIsOn) {
            clearTimeout(pending.timerId);
            pendingToggles.delete(key);
            const stateWord = ch.isOn ? "turned ON" : "turned OFF";
            showToast(`✅ ${pending.deviceName} ${stateWord}`, "success");
        }
    }
}

// Rendering
function render() {
    const devices = Array.from(devicesMap.values())
        .sort((a, b) => a.name.localeCompare(b.name));

    updateKpis(devices);

    const grid = document.getElementById("devices-grid");
    if (devices.length === 0) {
        grid.innerHTML = `
            <div class="empty-state">
                <h2>No Shelly devices registered</h2>
                <p>Add your first Gen1 or Gen2/Gen3 device to monitor and control it in real time.</p>
                <button class="btn-primary" onclick="openCreateModal()">+ Add First Shelly</button>
            </div>
        `;
        return;
    }

    grid.innerHTML = devices.map(renderDeviceCard).join("");
}

function updateKpis(devices) {
    const onlineCount = devices.filter(d => d.isOnline).length;
    let totalWatts = 0;
    for (const d of devices) {
        for (const ch of Object.values(d.channels || {})) {
            totalWatts += Number(ch.powerWatts || 0);
        }
    }

    document.getElementById("kpi-total").textContent = String(devices.length);
    document.getElementById("kpi-online").textContent = String(onlineCount);
    document.getElementById("kpi-watts").textContent = totalWatts.toFixed(1);
}

function renderDeviceCard(d) {
    const channels = Object.values(d.channels || {}).sort((a, b) => a.channel - b.channel);
    const channelsHtml = channels.map(ch => renderChannel(d, ch)).join("");
    const timeStr = d.lastUpdatedUtc ? new Date(d.lastUpdatedUtc).toLocaleTimeString() : "—";
    const genLabel = d.generation === "Gen1" ? "Gen1" : "Gen2 / Gen3";
    const encodedId = encodeURIComponent(d.deviceId);
    const escapedName = escapeHtml(d.name);

    return `
        <article class="card">
            <div class="card-header">
                <div>
                    <div class="device-title-row">
                        <span class="status-dot ${d.isOnline ? "online" : "offline"}"></span>
                        <h2 class="device-title">${escapedName}</h2>
                    </div>
                    <div class="device-id">${escapeHtml(d.deviceId)}</div>
                    <div class="topic-line">MQTT: ${escapeHtml(d.topicPrefix)}/#</div>
                </div>
                <div class="card-actions">
                    <button class="btn-icon-edit" type="button" onclick="openEditModal('${encodedId}')">
                        Edit
                    </button>
                    <button class="btn-icon-del" type="button" onclick="removeDevice('${encodedId}', '${escapedName}')">
                        Delete
                    </button>
                </div>
            </div>

            <div class="pills">
                <span class="pill ${d.isOnline ? "online" : "offline"}">${d.isOnline ? "Online" : "Offline"}</span>
                <span class="pill">${genLabel}</span>
                <span class="pill">Temp: ${d.temperatureC ?? "—"} °C</span>
                <span class="pill">Updated: ${timeStr}</span>
                ${d.overtemperature ? '<span class="pill warn">⚠ Overtemperature</span>' : ""}
            </div>

            ${channelsHtml}
        </article>
    `;
}

function renderChannel(device, ch) {
    const statusClass = ch.isOn === true ? "on" : ch.isOn === false ? "off" : "unknown";
    const statusText = ch.isOn === true ? "ON" : ch.isOn === false ? "OFF" : "NO DATA";
    const safeOrigin = escapeHtml(ch.lastChangeSource || "Initial");
    const encodedId = encodeURIComponent(device.deviceId);
    const escapedName = escapeHtml(device.name);

    return `
        <div class="channel">
            <div class="channel-top">
                <span class="channel-name">Channel ${ch.channel}</span>
                <span class="badge ${statusClass}">${statusText}</span>
            </div>

            <div class="channel-metrics">
                <div class="metric-box">
                    <div class="metric-label">Power</div>
                    <div class="metric-val">${Number(ch.powerWatts || 0).toFixed(1)} W</div>
                </div>
                <div class="metric-box">
                    <div class="metric-label">Energy</div>
                    <div class="metric-val">${Number(ch.energyWh || 0).toFixed(2)} Wh</div>
                </div>
                <div class="metric-box">
                    <div class="metric-label">Last change</div>
                    <div class="metric-val">
                        <span class="origin-badge origin-${safeOrigin}">${safeOrigin}</span>
                    </div>
                </div>
            </div>

            <div class="channel-actions">
                <button class="btn-on" onclick="sendCommand('${encodedId}', '${escapedName}', ${ch.channel}, 'on')">Turn ON</button>
                <button class="btn-off" onclick="sendCommand('${encodedId}', '${escapedName}', ${ch.channel}, 'off')">Turn OFF</button>
            </div>
        </div>
    `;
}

// Device & Global Actions
async function sendCommand(encodedDeviceId, deviceName, channel, action) {
    const deviceId = decodeURIComponent(encodedDeviceId);
    const key = `${deviceId}:${channel}`;
    const expectedIsOn = action === "on";

    if (pendingToggles.has(key)) {
        clearTimeout(pendingToggles.get(key).timerId);
        pendingToggles.delete(key);
    }

    const timerId = setTimeout(() => {
        pendingToggles.delete(key);
        showToast(`⚠️ No response from "${deviceName}" (check Wi-Fi or MQTT prefix)`, "warning");
    }, COMMAND_TIMEOUT_MS);

    pendingToggles.set(key, { expectedIsOn, deviceName, timerId });

    try {
        const res = await fetch(`/api/devices/${encodedDeviceId}/channels/${channel}/${action}`, {
            method: "POST"
        });
        if (!res.ok) {
            clearTimeout(timerId);
            pendingToggles.delete(key);
            const err = await res.json().catch(() => ({}));
            showToast(err.detail || "Failed to send command to Shelly", "error");
        }
    } catch {
        clearTimeout(timerId);
        pendingToggles.delete(key);
        showToast("Network error sending command", "error");
    }
}

async function refreshAll() {
    try {
        const res = await fetch("/api/devices/refresh", { method: "POST" });
        if (res.ok) {
            showToast("↻ Status refresh requested for all devices", "success");
        } else {
            showToast("Could not refresh (MQTT broker disconnected)", "error");
        }
    } catch {
        showToast("Network error requesting refresh", "error");
    }
}

async function turnOffAll() {
    if (!confirm("Are you sure you want to turn OFF all devices and channels?")) {
        return;
    }
    try {
        const res = await fetch("/api/devices/all-off", { method: "POST" });
        if (res.ok) {
            const data = await res.json().catch(() => ({}));
            showToast(`⏻ All-off sent (${data.commandsSent ?? 0} channel(s))`, "success");
        } else {
            showToast("Failed to send all-off command", "error");
        }
    } catch {
        showToast("Network error sending all-off", "error");
    }
}

async function removeDevice(encodedDeviceId, deviceName) {
    if (!confirm(`Are you sure you want to remove "${deviceName}"?`)) {
        return;
    }
    try {
        const res = await fetch(`/api/devices/${encodedDeviceId}`, { method: "DELETE" });
        if (res.ok) {
            showToast(`"${deviceName}" removed`, "success");
        } else {
            showToast("Failed to remove device", "error");
        }
    } catch {
        showToast("Network error removing device", "error");
    }
}

// Modal & Guided Form (Create + Edit)
function openCreateModal() {
    editingDeviceId = null;
    modalTitle.textContent = "Add a Shelly Device";
    modalSubtitle.textContent = "Choose a preset for your model or configure the parameters manually.";
    presetsSection.hidden = false;
    submitBtn.textContent = "Save & Subscribe";

    formEl.reset();
    idInput.disabled = false;
    idHint.textContent = "Found in /shelly or MQTT settings";
    advancedDetails.open = false;
    selectPreset("plug_gen1");

    formErrorEl.hidden = true;
    modalBackdrop.hidden = false;
    updateTopicPreview();
    setTimeout(() => nameInput.focus(), 50);
}

function openEditModal(encodedDeviceId) {
    const deviceId = decodeURIComponent(encodedDeviceId);
    const device = devicesMap.get(deviceId);
    if (!device) return;

    editingDeviceId = device.deviceId;
    modalTitle.textContent = `Edit "${device.name}"`;
    modalSubtitle.textContent = "Update the display name, Device ID, or MQTT prefix.";
    presetsSection.hidden = true;
    submitBtn.textContent = "Save Changes";

    nameInput.value = device.name;
    idInput.value = device.deviceId;
    idInput.disabled = false;
    idHint.textContent = "Update if changed on the device or entered incorrectly";

    setGeneration(device.generation || "Gen1");
    setChannels(Object.keys(device.channels || {}).length || 1);

    const customPrefix = device.customTopicPrefix || "";
    prefixInput.value = customPrefix;
    advancedDetails.open = Boolean(customPrefix);

    formErrorEl.hidden = true;
    modalBackdrop.hidden = false;
    updateTopicPreview();
    setTimeout(() => nameInput.focus(), 50);
}

function closeModal() {
    modalBackdrop.hidden = true;
}

modalBackdrop.addEventListener("click", (e) => {
    if (e.target === modalBackdrop) closeModal();
});

document.addEventListener("keydown", (e) => {
    if (e.key === "Escape" && !modalBackdrop.hidden) closeModal();
});

function selectPreset(presetKey) {
    const preset = PRESETS[presetKey];
    if (!preset) return;

    document.querySelectorAll(".preset-btn").forEach(btn => {
        btn.classList.toggle("active", btn.dataset.preset === presetKey);
    });

    nameInput.placeholder = preset.namePlaceholder;
    idInput.placeholder = preset.idPlaceholder;
    setGeneration(preset.generation);
    setChannels(preset.channels);
}

function setGeneration(gen) {
    selectedGeneration = gen;
    document.querySelectorAll(".seg-btn").forEach(btn => {
        btn.classList.toggle("active", btn.dataset.gen === gen);
    });
    updateTopicPreview();
}

function setChannels(count) {
    selectedChannels = Math.max(1, Math.min(16, count));
    channelDisplay.textContent = String(selectedChannels);
    btnMinus.disabled = selectedChannels <= 1;
    btnPlus.disabled = selectedChannels >= 16;
}

btnMinus.addEventListener("click", () => setChannels(selectedChannels - 1));
btnPlus.addEventListener("click", () => setChannels(selectedChannels + 1));

idInput.addEventListener("input", updateTopicPreview);
prefixInput.addEventListener("input", updateTopicPreview);

function updateTopicPreview() {
    const rawId = idInput.value.trim() || "shellyplug-s-XXXXXX";
    const customPrefix = prefixInput.value.trim().replace(/\/+$/, "");

    let prefix;
    let commandTopic;

    if (selectedGeneration === "Gen1") {
        prefix = customPrefix || `shellies/${rawId}`;
        commandTopic = `${prefix}/relay/0/command`;
    } else {
        prefix = customPrefix || rawId;
        commandTopic = `${prefix}/command/switch:0`;
    }

    document.getElementById("preview-sub").textContent = `${prefix}/#`;
    document.getElementById("preview-cmd").textContent = commandTopic;
}

formEl.addEventListener("submit", async (e) => {
    e.preventDefault();
    formErrorEl.hidden = true;

    const isEditing = editingDeviceId !== null;
    const name = nameInput.value.trim();
    const deviceId = idInput.value.trim();
    const topicPrefix = prefixInput.value.trim() || null;

    if (!name || !deviceId) {
        formErrorEl.textContent = "Display Name and Device ID are required.";
        formErrorEl.hidden = false;
        return;
    }

    submitBtn.disabled = true;
    submitBtn.textContent = "Saving...";

    const url = isEditing
        ? `/api/devices/${encodeURIComponent(editingDeviceId)}`
        : "/api/devices";
    const method = isEditing ? "PUT" : "POST";
    const payload = { name, deviceId, generation: selectedGeneration, channelCount: selectedChannels, topicPrefix };

    try {
        const res = await fetch(url, {
            method,
            headers: { "Content-Type": "application/json" },
            body: JSON.stringify(payload)
        });

        if (res.ok) {
            closeModal();
            showToast(
                isEditing
                    ? `✅ "${name}" updated`
                    : `✅ "${name}" added and listening via MQTT`,
                "success"
            );
        } else {
            const err = await res.json().catch(() => ({}));
            formErrorEl.textContent = err.error || "Could not save device.";
            formErrorEl.hidden = false;
        }
    } catch {
        formErrorEl.textContent = "Connection error calling API.";
        formErrorEl.hidden = false;
    } finally {
        submitBtn.disabled = false;
        submitBtn.textContent = isEditing ? "Save Changes" : "Save & Subscribe";
    }
});

// Toasts
function showToast(message, type = "success") {
    const stack = document.getElementById("toast-stack");
    const toast = document.createElement("div");
    toast.className = `toast ${type}`;
    toast.textContent = message;
    stack.appendChild(toast);

    setTimeout(() => {
        toast.remove();
    }, 4000);
}

function escapeHtml(value) {
    return String(value ?? "")
        .replaceAll("&", "&amp;")
        .replaceAll("<", "&lt;")
        .replaceAll(">", "&gt;")
        .replaceAll('"', "&quot;")
        .replaceAll("'", "&#39;");
}

// Init defaults
selectPreset("plug_gen1");
