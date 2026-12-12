namespace ShellyCloudHub.Api.Models;

public record MqttTelemetryUpdate
{
    public bool? IsOnline { get; init; }
    public double? DeviceTemperatureC { get; init; }
    public bool? Overtemperature { get; init; }
    public int? Channel { get; init; }
    public bool? ChannelIsOn { get; init; }
    public double? ChannelPowerWatts { get; init; }
    public double? ChannelEnergyWh { get; init; }
    public double? ChannelTemperatureC { get; init; }
}
