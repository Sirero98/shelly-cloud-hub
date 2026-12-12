using ShellyCloudHub.Api.Models;

namespace ShellyCloudHub.Api.Protocols;

public interface IShellyProtocolAdapter
{
    ShellyGeneration Generation { get; }
    string ResolveTopicPrefix(string deviceId, string? customPrefix);
    string GetSubscriptionFilter(string topicPrefix);
    (string Topic, string Payload) BuildRelayCommand(string topicPrefix, int channel, bool turnOn);
    (string Topic, string Payload)? BuildStatusRequest(string topicPrefix);
    bool TryParseMessage(string topicPrefix, string topic, string payload, out MqttTelemetryUpdate update);
}
