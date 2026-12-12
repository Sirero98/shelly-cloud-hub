using ShellyCloudHub.Api.Models;
using ShellyCloudHub.Api.Protocols;

namespace ShellyCloudHub.Api.Services;

public sealed class ShellyRegistryService
{
    private readonly Lock _lock = new();
    private readonly DeviceConfigStore _store;
    private readonly Dictionary<ShellyGeneration, IShellyProtocolAdapter> _adapters;
    private readonly Dictionary<string, ShellyDeviceConfig> _configs = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, ShellyDeviceState> _states = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<(string DeviceId, int Channel), (bool TargetIsOn, DateTimeOffset ExpiresUtc)> _pendingCommands = new();

    public ShellyRegistryService(
        DeviceConfigStore store,
        IEnumerable<IShellyProtocolAdapter> adapters)
    {
        _store = store;
        _adapters = adapters.ToDictionary(a => a.Generation);

        foreach (var config in _store.Load())
        {
            _configs[config.DeviceId] = config;
            _states[config.DeviceId] = CreateInitialState(config);
        }
    }

    public IReadOnlyCollection<ShellyDeviceState> GetAll()
    {
        lock (_lock)
        {
            return _states.Values
                .OrderBy(d => d.Name, StringComparer.OrdinalIgnoreCase)
                .ToList();
        }
    }

    public ShellyDeviceState? GetById(string deviceId)
    {
        lock (_lock)
        {
            return _states.GetValueOrDefault(deviceId);
        }
    }

    public IShellyProtocolAdapter GetAdapter(ShellyGeneration generation) =>
        _adapters.TryGetValue(generation, out var adapter)
            ? adapter
            : throw new InvalidOperationException($"No protocol adapter registered for {generation}.");

    public ShellyDeviceState RegisterDevice(ShellyDeviceConfig config)
    {
        var cleanConfig = NormalizeConfig(config);

        lock (_lock)
        {
            var state = CreateInitialState(cleanConfig);
            _configs[cleanConfig.DeviceId] = cleanConfig;
            _states[cleanConfig.DeviceId] = state;
            _store.Save(_configs.Values);
            return state;
        }
    }

    public bool UpdateDevice(
        string deviceId,
        ShellyDeviceConfig updatedConfig,
        out ShellyDeviceState? updatedState,
        out string? oldFilter,
        out string? newFilter,
        out string? conflictError)
    {
        lock (_lock)
        {
            if (!_states.TryGetValue(deviceId, out var existingState))
            {
                updatedState = null;
                oldFilter = null;
                newFilter = null;
                conflictError = null;
                return false;
            }

            var cleanConfig = NormalizeConfig(updatedConfig);
            var idChanged = !string.Equals(existingState.DeviceId, cleanConfig.DeviceId, StringComparison.OrdinalIgnoreCase);

            if (idChanged && _states.ContainsKey(cleanConfig.DeviceId))
            {
                updatedState = null;
                oldFilter = null;
                newFilter = null;
                conflictError = $"Another device with Device ID '{cleanConfig.DeviceId}' already exists.";
                return false;
            }

            var oldAdapter = GetAdapter(existingState.Generation);
            var newAdapter = GetAdapter(cleanConfig.Generation);

            var previousFilter = oldAdapter.GetSubscriptionFilter(existingState.TopicPrefix);
            var nextPrefix = newAdapter.ResolveTopicPrefix(cleanConfig.DeviceId, cleanConfig.TopicPrefix);
            var nextFilter = newAdapter.GetSubscriptionFilter(nextPrefix);

            var subscriptionChanged =
                !string.Equals(previousFilter, nextFilter, StringComparison.Ordinal) ||
                existingState.Generation != cleanConfig.Generation;

            oldFilter = subscriptionChanged ? previousFilter : null;
            newFilter = subscriptionChanged ? nextFilter : null;
            conflictError = null;

            var nextChannels = new Dictionary<int, ShellyChannelState>();
            for (var i = 0; i < cleanConfig.ChannelCount; i++)
            {
                if (!subscriptionChanged && existingState.Channels.TryGetValue(i, out var existingChannel))
                    nextChannels[i] = existingChannel;
                else
                    nextChannels[i] = new ShellyChannelState { Channel = i };
            }

            if (subscriptionChanged || idChanged)
                ClearPendingCommandsForDevice(existingState.DeviceId);

            if (idChanged)
            {
                _configs.Remove(existingState.DeviceId);
                _states.Remove(existingState.DeviceId);
            }

            updatedState = existingState with
            {
                DeviceId = cleanConfig.DeviceId,
                Name = cleanConfig.Name,
                Generation = cleanConfig.Generation,
                TopicPrefix = nextPrefix,
                CustomTopicPrefix = cleanConfig.TopicPrefix,
                IsOnline = subscriptionChanged ? false : existingState.IsOnline,
                TemperatureC = subscriptionChanged ? null : existingState.TemperatureC,
                Overtemperature = !subscriptionChanged && existingState.Overtemperature,
                Channels = nextChannels,
                LastUpdatedUtc = subscriptionChanged ? null : existingState.LastUpdatedUtc
            };

            _configs[cleanConfig.DeviceId] = cleanConfig;
            _states[cleanConfig.DeviceId] = updatedState;
            _store.Save(_configs.Values);
            return true;
        }
    }

    private static ShellyDeviceConfig NormalizeConfig(ShellyDeviceConfig config) => config with
    {
        DeviceId = config.DeviceId.Trim(),
        Name = string.IsNullOrWhiteSpace(config.Name) ? config.DeviceId.Trim() : config.Name.Trim(),
        ChannelCount = Math.Clamp(config.ChannelCount, 1, 16),
        TopicPrefix = string.IsNullOrWhiteSpace(config.TopicPrefix) ? null : config.TopicPrefix.Trim()
    };

    public bool RemoveDevice(string deviceId, out string? subscriptionFilter)
    {
        lock (_lock)
        {
            if (!_states.TryGetValue(deviceId, out var existing))
            {
                subscriptionFilter = null;
                return false;
            }

            subscriptionFilter = GetAdapter(existing.Generation).GetSubscriptionFilter(existing.TopicPrefix);

            _states.Remove(deviceId);
            _configs.Remove(deviceId);
            ClearPendingCommandsForDevice(deviceId);

            _store.Save(_configs.Values);
            return true;
        }
    }

    public void RegisterPendingRemoteCommand(string deviceId, int channel, bool targetIsOn)
    {
        lock (_lock)
        {
            _pendingCommands[(deviceId.ToLowerInvariant(), channel)] =
                (targetIsOn, DateTimeOffset.UtcNow.AddSeconds(10));
        }
    }

    public ShellyDeviceState? HandleMqttMessage(string topic, string payload)
    {
        lock (_lock)
        {
            var device = FindDeviceByTopic(topic);
            if (device is null)
                return null;

            var adapter = GetAdapter(device.Generation);
            if (!adapter.TryParseMessage(device.TopicPrefix, topic, payload, out var update))
                return null;

            var updated = ApplyTelemetryUpdate(device, update);
            _states[device.DeviceId] = updated;
            return updated;
        }
    }

    private ShellyDeviceState? FindDeviceByTopic(string topic) =>
        _states.Values
            .Where(d => topic.StartsWith($"{d.TopicPrefix}/", StringComparison.Ordinal))
            .OrderByDescending(d => d.TopicPrefix.Length)
            .FirstOrDefault();

    private ShellyDeviceState ApplyTelemetryUpdate(ShellyDeviceState device, MqttTelemetryUpdate update)
    {
        var now = DateTimeOffset.UtcNow;
        var channels = device.Channels;

        if (update.Channel is { } chIndex)
        {
            var existing = channels.TryGetValue(chIndex, out var ch)
                ? ch
                : new ShellyChannelState { Channel = chIndex };

            var nextChannel = ApplyChannelUpdate(device.DeviceId, chIndex, existing, update, now);
            channels = new Dictionary<int, ShellyChannelState>(channels)
            {
                [chIndex] = nextChannel
            };
        }

        return device with
        {
            IsOnline = update.IsOnline ?? true,
            TemperatureC = update.DeviceTemperatureC ?? device.TemperatureC,
            Overtemperature = update.Overtemperature ?? device.Overtemperature,
            Channels = channels,
            LastUpdatedUtc = now
        };
    }

    private ShellyChannelState ApplyChannelUpdate(
        string deviceId,
        int channel,
        ShellyChannelState current,
        MqttTelemetryUpdate update,
        DateTimeOffset now)
    {
        var isOn = current.IsOn;
        var source = current.LastChangeSource;
        var changeUtc = current.LastChangeUtc;

        if (update.ChannelIsOn is { } newIsOn)
        {
            if (current.IsOn is null)
            {
                source = "Initial";
                changeUtc = now;
            }
            else if (current.IsOn != newIsOn)
            {
                source = ResolveChangeSource(deviceId, channel, newIsOn);
                changeUtc = now;
            }
            isOn = newIsOn;
        }

        return current with
        {
            IsOn = isOn,
            PowerWatts = update.ChannelPowerWatts ?? current.PowerWatts,
            EnergyWh = update.ChannelEnergyWh ?? current.EnergyWh,
            TemperatureC = update.ChannelTemperatureC ?? current.TemperatureC,
            LastChangeSource = source,
            LastChangeUtc = changeUtc
        };
    }

    private string ResolveChangeSource(string deviceId, int channel, bool newIsOn)
    {
        var key = (deviceId.ToLowerInvariant(), channel);
        if (_pendingCommands.TryGetValue(key, out var pending))
        {
            _pendingCommands.Remove(key);
            var isExpectedRemote = pending.TargetIsOn == newIsOn && DateTimeOffset.UtcNow <= pending.ExpiresUtc;
            return isExpectedRemote ? "Remote" : "Manual";
        }

        return "Manual";
    }

    private void ClearPendingCommandsForDevice(string deviceId)
    {
        var keys = _pendingCommands.Keys
            .Where(k => k.DeviceId.Equals(deviceId, StringComparison.OrdinalIgnoreCase))
            .ToList();

        foreach (var key in keys)
            _pendingCommands.Remove(key);
    }

    private ShellyDeviceState CreateInitialState(ShellyDeviceConfig config)
    {
        var adapter = GetAdapter(config.Generation);
        var prefix = adapter.ResolveTopicPrefix(config.DeviceId, config.TopicPrefix);

        var channels = Enumerable.Range(0, config.ChannelCount)
            .ToDictionary(i => i, i => new ShellyChannelState { Channel = i });

        return new ShellyDeviceState
        {
            DeviceId = config.DeviceId,
            Name = config.Name,
            Generation = config.Generation,
            TopicPrefix = prefix,
            CustomTopicPrefix = config.TopicPrefix,
            Channels = channels
        };
    }
}
