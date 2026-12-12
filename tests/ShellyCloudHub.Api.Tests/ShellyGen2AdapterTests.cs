using ShellyCloudHub.Api.Protocols;

namespace ShellyCloudHub.Api.Tests;

public class ShellyGen2AdapterTests
{
    private readonly ShellyGen2Adapter _adapter = new();
    private const string Prefix = "shellypro4pm-112233445566";

    [Fact]
    public void BuildRelayCommand_FormatsGen2SwitchTopic()
    {
        var (topic, payload) = _adapter.BuildRelayCommand(Prefix, 2, true);

        Assert.Equal($"{Prefix}/command/switch:2", topic);
        Assert.Equal("on", payload);
    }

    [Fact]
    public void TryParseMessage_ParsesSwitchStatusJson()
    {
        const string json = """
            {
              "id": 1,
              "output": true,
              "apower": 48.2,
              "aenergy": { "total": 123.456 },
              "temperature": { "tC": 41.3 },
              "errors": []
            }
            """;

        var matched = _adapter.TryParseMessage(Prefix, $"{Prefix}/status/switch:1", json, out var update);

        Assert.True(matched);
        Assert.Equal(1, update.Channel);
        Assert.True(update.ChannelIsOn);
        Assert.Equal(48.2, update.ChannelPowerWatts);
        Assert.Equal(123.456, update.ChannelEnergyWh);
        Assert.Equal(41.3, update.DeviceTemperatureC);
        Assert.False(update.Overtemperature);
    }

    [Fact]
    public void TryParseMessage_DetectsOvertemperatureError()
    {
        const string json = """
            {
              "id": 0,
              "output": false,
              "errors": ["overtemp"]
            }
            """;

        var matched = _adapter.TryParseMessage(Prefix, $"{Prefix}/status/switch:0", json, out var update);

        Assert.True(matched);
        Assert.True(update.Overtemperature);
    }
}
