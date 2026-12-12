using ShellyCloudHub.Api.Protocols;

namespace ShellyCloudHub.Api.Tests;

public class ShellyGen1AdapterTests
{
    private readonly ShellyGen1Adapter _adapter = new();
    private const string Prefix = "shellies/shellyplug-s-AABBCCDDEEFF";

    [Fact]
    public void ResolveTopicPrefix_UsesShelliesPrefix_WhenCustomIsEmpty()
    {
        var prefix = _adapter.ResolveTopicPrefix("shellyplug-s-AABBCCDDEEFF", null);
        Assert.Equal(Prefix, prefix);
    }

    [Fact]
    public void ResolveTopicPrefix_UsesCustomPrefix_WhenProvided()
    {
        var prefix = _adapter.ResolveTopicPrefix("shellyplug-s-AABBCCDDEEFF", "shellies/cocina/");
        Assert.Equal("shellies/cocina", prefix);
    }

    [Fact]
    public void BuildRelayCommand_FormatsGen1TopicAndPayload()
    {
        var (topicOn, payloadOn) = _adapter.BuildRelayCommand(Prefix, 0, true);
        var (topicOff, payloadOff) = _adapter.BuildRelayCommand(Prefix, 0, false);

        Assert.Equal($"{Prefix}/relay/0/command", topicOn);
        Assert.Equal("on", payloadOn);
        Assert.Equal($"{Prefix}/relay/0/command", topicOff);
        Assert.Equal("off", payloadOff);
    }

    [Fact]
    public void TryParseMessage_ParsesRelayStatePowerEnergyAndTemperature()
    {
        Assert.True(_adapter.TryParseMessage(Prefix, $"{Prefix}/online", "true", out var online));
        Assert.True(online.IsOnline);

        Assert.True(_adapter.TryParseMessage(Prefix, $"{Prefix}/relay/0", "on", out var relay));
        Assert.Equal(0, relay.Channel);
        Assert.True(relay.ChannelIsOn);

        Assert.True(_adapter.TryParseMessage(Prefix, $"{Prefix}/relay/0/power", "124.55", out var power));
        Assert.Equal(0, power.Channel);
        Assert.Equal(124.55, power.ChannelPowerWatts);

        // Gen1 reports energy in Watt-minutes (Wmin): 90 Wmin = 1.5 Wh
        Assert.True(_adapter.TryParseMessage(Prefix, $"{Prefix}/relay/0/energy", "90", out var energy));
        Assert.Equal(0, energy.Channel);
        Assert.Equal(1.5, energy.ChannelEnergyWh);

        Assert.True(_adapter.TryParseMessage(Prefix, $"{Prefix}/temperature", "34.75", out var temp));
        Assert.Equal(34.75, temp.DeviceTemperatureC);
    }

    [Fact]
    public void TryParseMessage_IgnoresMessagesFromOtherDevices()
    {
        var matched = _adapter.TryParseMessage(Prefix, "shellies/other-device/relay/0", "on", out _);
        Assert.False(matched);
    }
}
