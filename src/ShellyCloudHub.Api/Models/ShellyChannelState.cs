namespace ShellyCloudHub.Api.Models;

public record ShellyChannelState
{
    public int Channel { get; init; }
    public bool? IsOn { get; init; }
    public double PowerWatts { get; init; }
    public double EnergyWh { get; init; }
    public double? TemperatureC { get; init; }
    public string LastChangeSource { get; init; } = "Initial";
    public DateTimeOffset? LastChangeUtc { get; init; }
}
