using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.FileProviders;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging.Abstractions;
using ShellyCloudHub.Api.Models;
using ShellyCloudHub.Api.Protocols;
using ShellyCloudHub.Api.Services;

namespace ShellyCloudHub.Api.Tests;

public sealed class ShellyRegistryServiceTests : IDisposable
{
    private readonly string _tempDir;

    public ShellyRegistryServiceTests()
    {
        _tempDir = Path.Combine(Path.GetTempPath(), $"shelly-tests-{Guid.NewGuid():N}");
        Directory.CreateDirectory(_tempDir);
    }

    public void Dispose()
    {
        if (Directory.Exists(_tempDir))
            Directory.Delete(_tempDir, recursive: true);
    }

    private ShellyRegistryService CreateRegistry()
    {
        var config = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["Shelly:DataDir"] = _tempDir
            })
            .Build();

        var env = new FakeHostEnvironment(_tempDir);
        var store = new DeviceConfigStore(config, env, NullLogger<DeviceConfigStore>.Instance);
        IShellyProtocolAdapter[] adapters = [new ShellyGen1Adapter(), new ShellyGen2Adapter()];

        return new ShellyRegistryService(store, adapters);
    }

    [Fact]
    public void HandleMqttMessage_DistinguishesInitialManualAndRemoteChanges()
    {
        var registry = CreateRegistry();
        const string id = "shellyplug-s-AABBCCDDEEFF";
        registry.RegisterDevice(new ShellyDeviceConfig(id, "Living Room", ShellyGeneration.Gen1, 1));

        // 1. First read -> Initial
        var initial = registry.HandleMqttMessage($"shellies/{id}/relay/0", "off");
        Assert.NotNull(initial);
        Assert.False(initial.Channels[0].IsOn);
        Assert.Equal("Initial", initial.Channels[0].LastChangeSource);

        // 2. Toggle without pending command -> Manual
        var manual = registry.HandleMqttMessage($"shellies/{id}/relay/0", "on");
        Assert.NotNull(manual);
        Assert.True(manual.Channels[0].IsOn);
        Assert.Equal("Manual", manual.Channels[0].LastChangeSource);

        // 3. Toggle matching pending command -> Remote
        registry.RegisterPendingRemoteCommand(id, 0, false);
        var remote = registry.HandleMqttMessage($"shellies/{id}/relay/0", "off");
        Assert.NotNull(remote);
        Assert.False(remote.Channels[0].IsOn);
        Assert.Equal("Remote", remote.Channels[0].LastChangeSource);
    }

    [Fact]
    public void UpdateDevice_RenamesNameWithoutResettingLiveState()
    {
        var registry = CreateRegistry();
        const string id = "shellyplug-s-AABBCCDDEEFF";
        registry.RegisterDevice(new ShellyDeviceConfig(id, "Before", ShellyGeneration.Gen1, 1));
        registry.HandleMqttMessage($"shellies/{id}/relay/0", "on");

        var ok = registry.UpdateDevice(
            id,
            new ShellyDeviceConfig(id, "After", ShellyGeneration.Gen1, 1),
            out var updated,
            out var oldFilter,
            out var newFilter,
            out var conflict);

        Assert.True(ok);
        Assert.Null(conflict);
        Assert.Null(oldFilter);
        Assert.Null(newFilter);
        Assert.NotNull(updated);
        Assert.Equal("After", updated.Name);
        Assert.True(updated.IsOnline);
        Assert.True(updated.Channels[0].IsOn);
    }

    [Fact]
    public void UpdateDevice_RenamesDeviceIdAndReturnsSubscriptionFilters()
    {
        var registry = CreateRegistry();
        const string oldId = "shellyplug-s-OLD111";
        const string newId = "shellyplug-s-NEW222";
        registry.RegisterDevice(new ShellyDeviceConfig(oldId, "Kitchen", ShellyGeneration.Gen1, 1));

        var ok = registry.UpdateDevice(
            oldId,
            new ShellyDeviceConfig(newId, "Kitchen", ShellyGeneration.Gen1, 1),
            out var updated,
            out var oldFilter,
            out var newFilter,
            out var conflict);

        Assert.True(ok);
        Assert.Null(conflict);
        Assert.Equal($"shellies/{oldId}/#", oldFilter);
        Assert.Equal($"shellies/{newId}/#", newFilter);
        Assert.NotNull(updated);
        Assert.Equal(newId, updated.DeviceId);
        Assert.Null(registry.GetById(oldId));
        Assert.NotNull(registry.GetById(newId));
    }

    [Fact]
    public void UpdateDevice_RejectsCollisionWithAnotherExistingDeviceId()
    {
        var registry = CreateRegistry();
        registry.RegisterDevice(new ShellyDeviceConfig("id-1", "One", ShellyGeneration.Gen1, 1));
        registry.RegisterDevice(new ShellyDeviceConfig("id-2", "Two", ShellyGeneration.Gen1, 1));

        var ok = registry.UpdateDevice(
            "id-1",
            new ShellyDeviceConfig("id-2", "One", ShellyGeneration.Gen1, 1),
            out _,
            out _,
            out _,
            out var conflict);

        Assert.False(ok);
        Assert.NotNull(conflict);
    }

    private sealed class FakeHostEnvironment(string contentRootPath) : IHostEnvironment
    {
        public string EnvironmentName { get; set; } = Environments.Development;
        public string ApplicationName { get; set; } = "ShellyCloudHub.Api.Tests";
        public string ContentRootPath { get; set; } = contentRootPath;
        public IFileProvider ContentRootFileProvider { get; set; } = new NullFileProvider();
    }
}
