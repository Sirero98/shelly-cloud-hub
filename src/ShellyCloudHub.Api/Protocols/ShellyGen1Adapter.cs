using System.Globalization;
using ShellyCloudHub.Api.Models;

namespace ShellyCloudHub.Api.Protocols;

public sealed class ShellyGen1Adapter : IShellyProtocolAdapter
{
    public ShellyGeneration Generation => ShellyGeneration.Gen1;

    public string ResolveTopicPrefix(string deviceId, string? customPrefix) =>
        string.IsNullOrWhiteSpace(customPrefix)
            ? $"shellies/{deviceId.Trim()}"
            : customPrefix.Trim().TrimEnd('/');

    public string GetSubscriptionFilter(string topicPrefix) => $"{topicPrefix}/#";

    public (string Topic, string Payload) BuildRelayCommand(string topicPrefix, int channel, bool turnOn) =>
        ($"{topicPrefix}/relay/{channel}/command", turnOn ? "on" : "off");

    public (string Topic, string Payload)? BuildStatusRequest(string topicPrefix) =>
        ("shellies/command", "update");

    public bool TryParseMessage(string topicPrefix, string topic, string payload, out MqttTelemetryUpdate update)
    {
        update = new MqttTelemetryUpdate();
        var prefixWithSlash = $"{topicPrefix}/";
        if (!topic.StartsWith(prefixWithSlash, StringComparison.Ordinal))
            return false;

        var subtopic = topic[prefixWithSlash.Length..];

        return subtopic.StartsWith("relay/", StringComparison.Ordinal)
            ? TryParseRelayTopic(subtopic, payload, out update)
            : TryParseDeviceTopic(subtopic, payload, out update);
    }

    private static bool TryParseDeviceTopic(string subtopic, string payload, out MqttTelemetryUpdate update)
    {
        update = new MqttTelemetryUpdate();

        if (subtopic == "online")
        {
            update = new MqttTelemetryUpdate
            {
                IsOnline = payload.Equals("true", StringComparison.OrdinalIgnoreCase)
            };
            return true;
        }

        if (subtopic == "temperature" &&
            double.TryParse(payload, CultureInfo.InvariantCulture, out var tempC))
        {
            update = new MqttTelemetryUpdate { DeviceTemperatureC = tempC };
            return true;
        }

        if (subtopic == "overtemperature")
        {
            update = new MqttTelemetryUpdate { Overtemperature = payload == "1" };
            return true;
        }

        return false;
    }

    private static bool TryParseRelayTopic(string subtopic, string payload, out MqttTelemetryUpdate update)
    {
        update = new MqttTelemetryUpdate();
        var parts = subtopic.Split('/', StringSplitOptions.RemoveEmptyEntries);

        if (parts.Length < 2 || !int.TryParse(parts[1], CultureInfo.InvariantCulture, out var channel))
            return false;

        if (parts.Length == 2 &&
            (payload.Equals("on", StringComparison.OrdinalIgnoreCase) ||
             payload.Equals("off", StringComparison.OrdinalIgnoreCase)))
        {
            update = new MqttTelemetryUpdate
            {
                Channel = channel,
                ChannelIsOn = payload.Equals("on", StringComparison.OrdinalIgnoreCase)
            };
            return true;
        }

        if (parts.Length == 3 && parts[2] == "power" &&
            double.TryParse(payload, CultureInfo.InvariantCulture, out var watts))
        {
            update = new MqttTelemetryUpdate { Channel = channel, ChannelPowerWatts = watts };
            return true;
        }

        if (parts.Length == 3 && parts[2] == "energy" &&
            double.TryParse(payload, CultureInfo.InvariantCulture, out var wmin))
        {
            update = new MqttTelemetryUpdate
            {
                Channel = channel,
                ChannelEnergyWh = Math.Round(wmin / 60.0, 3)
            };
            return true;
        }

        return false;
    }
}
