namespace ShellyCloudHub.Api.Models;

public record UpdateDeviceRequest(
    string Name,
    ShellyGeneration Generation = ShellyGeneration.Gen1,
    int ChannelCount = 1,
    string? TopicPrefix = null,
    string? DeviceId = null);
