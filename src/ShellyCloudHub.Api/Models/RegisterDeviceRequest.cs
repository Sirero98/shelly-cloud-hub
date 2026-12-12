namespace ShellyCloudHub.Api.Models;

public record RegisterDeviceRequest(
    string DeviceId,
    string Name,
    ShellyGeneration Generation = ShellyGeneration.Gen1,
    int ChannelCount = 1,
    string? TopicPrefix = null);
