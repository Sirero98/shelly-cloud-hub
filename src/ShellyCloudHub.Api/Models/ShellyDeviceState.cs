namespace ShellyCloudHub.Api.Models;

public record ShellyDeviceState
{
    public string DeviceId { get; init; } = string.Empty;
    public string Name { get; init; } = string.Empty;
    public ShellyGeneration Generation { get; init; }
    public string TopicPrefix { get; init; } = string.Empty;
    public string? CustomTopicPrefix { get; init; }
    public bool IsOnline { get; init; }
    public double? TemperatureC { get; init; }
    public bool Overtemperature { get; init; }
    public IReadOnlyDictionary<int, ShellyChannelState> Channels { get; init; } =
        new Dictionary<int, ShellyChannelState>();
    public DateTimeOffset? LastUpdatedUtc { get; init; }
}
