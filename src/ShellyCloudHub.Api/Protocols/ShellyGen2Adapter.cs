using System.Globalization;
using System.Text.Json;
using ShellyCloudHub.Api.Models;

namespace ShellyCloudHub.Api.Protocols;

public sealed class ShellyGen2Adapter : IShellyProtocolAdapter
{
    public ShellyGeneration Generation => ShellyGeneration.Gen2Plus;

    public string ResolveTopicPrefix(string deviceId, string? customPrefix) =>
        string.IsNullOrWhiteSpace(customPrefix)
            ? deviceId.Trim()
            : customPrefix.Trim().TrimEnd('/');

    public string GetSubscriptionFilter(string topicPrefix) => $"{topicPrefix}/#";

    public (string Topic, string Payload) BuildRelayCommand(string topicPrefix, int channel, bool turnOn) =>
        ($"{topicPrefix}/command/switch:{channel}", turnOn ? "on" : "off");

    public (string Topic, string Payload)? BuildStatusRequest(string topicPrefix) =>
        ($"{topicPrefix}/command", "status_update");

    public bool TryParseMessage(string topicPrefix, string topic, string payload, out MqttTelemetryUpdate update)
    {
        update = new MqttTelemetryUpdate();
        var prefixWithSlash = $"{topicPrefix}/";
        if (!topic.StartsWith(prefixWithSlash, StringComparison.Ordinal))
            return false;

        var subtopic = topic[prefixWithSlash.Length..];

        if (subtopic == "online")
        {
            update = new MqttTelemetryUpdate
            {
                IsOnline = payload.Equals("true", StringComparison.OrdinalIgnoreCase)
            };
            return true;
        }

        if (!subtopic.StartsWith("status/switch:", StringComparison.Ordinal))
            return false;

        var channelStr = subtopic["status/switch:".Length..];
        if (!int.TryParse(channelStr, CultureInfo.InvariantCulture, out var channel))
            return false;

        return TryParseSwitchStatusJson(channel, payload, out update);
    }

    private static bool TryParseSwitchStatusJson(int channel, string payload, out MqttTelemetryUpdate update)
    {
        update = new MqttTelemetryUpdate();
        try
        {
            using var doc = JsonDocument.Parse(payload);
            var root = doc.RootElement;

            bool? isOn = null;
            if (root.TryGetProperty("output", out var outputEl) &&
                (outputEl.ValueKind == JsonValueKind.True || outputEl.ValueKind == JsonValueKind.False))
            {
                isOn = outputEl.GetBoolean();
            }

            double? watts = root.TryGetProperty("apower", out var apowerEl) && apowerEl.TryGetDouble(out var w)
                ? w
                : null;

            double? energyWh = null;
            if (root.TryGetProperty("aenergy", out var aenergyEl) &&
                aenergyEl.ValueKind == JsonValueKind.Object &&
                aenergyEl.TryGetProperty("total", out var totalEl) &&
                totalEl.TryGetDouble(out var totalWh))
            {
                energyWh = Math.Round(totalWh, 3);
            }

            double? tempC = null;
            if (root.TryGetProperty("temperature", out var tempObj) &&
                tempObj.ValueKind == JsonValueKind.Object &&
                tempObj.TryGetProperty("tC", out var tcEl) &&
                tcEl.TryGetDouble(out var tc))
            {
                tempC = tc;
            }

            bool? overtemp = null;
            if (root.TryGetProperty("errors", out var errorsEl) && errorsEl.ValueKind == JsonValueKind.Array)
            {
                overtemp = false;
                foreach (var err in errorsEl.EnumerateArray())
                {
                    if (err.GetString()?.Contains("overtemp", StringComparison.OrdinalIgnoreCase) == true)
                    {
                        overtemp = true;
                        break;
                    }
                }
            }

            update = new MqttTelemetryUpdate
            {
                Channel = channel,
                ChannelIsOn = isOn,
                ChannelPowerWatts = watts,
                ChannelEnergyWh = energyWh,
                ChannelTemperatureC = tempC,
                DeviceTemperatureC = tempC,
                Overtemperature = overtemp
            };
            return true;
        }
        catch (JsonException)
        {
            return false;
        }
    }
}
