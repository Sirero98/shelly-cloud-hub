using System.Text.Json;
using System.Text.Json.Serialization;
using ShellyCloudHub.Api.Models;

namespace ShellyCloudHub.Api.Services;

public sealed class DeviceConfigStore
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        Converters = { new JsonStringEnumConverter() }
    };

    private readonly string _devicesFilePath;
    private readonly IConfiguration _config;
    private readonly ILogger<DeviceConfigStore> _logger;

    public DeviceConfigStore(
        IConfiguration config,
        IHostEnvironment env,
        ILogger<DeviceConfigStore> logger)
    {
        _config = config;
        _logger = logger;
        var dataDir = config["Shelly:DataDir"];
        var baseDir = string.IsNullOrWhiteSpace(dataDir) ? env.ContentRootPath : dataDir;
        _devicesFilePath = Path.Combine(baseDir, "devices.json");
    }

    public List<ShellyDeviceConfig> Load()
    {
        var list = LoadFromFile() ?? LoadFromConfiguration();
        var normalized = list
            .Where(d => !string.IsNullOrWhiteSpace(d.DeviceId))
            .Select(Normalize)
            .ToList();

        if (normalized.Count > 0 && !File.Exists(_devicesFilePath))
            Save(normalized);

        return normalized;
    }

    public void Save(IEnumerable<ShellyDeviceConfig> configs)
    {
        try
        {
            var dir = Path.GetDirectoryName(_devicesFilePath);
            if (!string.IsNullOrEmpty(dir))
                Directory.CreateDirectory(dir);

            var ordered = configs
                .OrderBy(c => c.Name, StringComparer.OrdinalIgnoreCase)
                .ToList();

            var json = JsonSerializer.Serialize(ordered, JsonOptions);
            File.WriteAllText(_devicesFilePath, json);
        }
        catch (Exception ex)
        {
            _logger.LogWarning("Failed to save devices.json: {Message}", ex.Message);
        }
    }

    private List<ShellyDeviceConfig>? LoadFromFile()
    {
        if (!File.Exists(_devicesFilePath))
            return null;

        try
        {
            var json = File.ReadAllText(_devicesFilePath);
            var loaded = JsonSerializer.Deserialize<List<ShellyDeviceConfig>>(json, JsonOptions);
            return loaded is { Count: > 0 } ? loaded : null;
        }
        catch (Exception ex)
        {
            _logger.LogWarning("Failed to read {Path}: {Message}", _devicesFilePath, ex.Message);
            return null;
        }
    }

    private List<ShellyDeviceConfig> LoadFromConfiguration()
    {
        var fromArray = _config.GetSection("Shelly:Devices").Get<List<ShellyDeviceConfig>>();
        if (fromArray is { Count: > 0 })
            return fromArray;

        var legacyId = _config["Shelly:DeviceId"];
        return string.IsNullOrWhiteSpace(legacyId)
            ? []
            : [new ShellyDeviceConfig(legacyId, "Primary Shelly", ShellyGeneration.Gen1, 1)];
    }

    private static ShellyDeviceConfig Normalize(ShellyDeviceConfig item) => item with
    {
        DeviceId = item.DeviceId.Trim(),
        Name = string.IsNullOrWhiteSpace(item.Name) ? item.DeviceId.Trim() : item.Name.Trim(),
        ChannelCount = Math.Clamp(item.ChannelCount, 1, 16),
        TopicPrefix = string.IsNullOrWhiteSpace(item.TopicPrefix) ? null : item.TopicPrefix.Trim()
    };
}
