using Microsoft.AspNetCore.SignalR;
using MQTTnet;
using MQTTnet.Protocol;
using ShellyCloudHub.Api.Hubs;
using ShellyCloudHub.Api.Models;
using ShellyCloudHub.Api.Services;

namespace ShellyCloudHub.Api.Workers;

public sealed class ShellyMqttWorker : BackgroundService
{
    private readonly ILogger<ShellyMqttWorker> _logger;
    private readonly IConfiguration _config;
    private readonly ShellyRegistryService _registry;
    private readonly IHubContext<ShellyHub> _hubContext;
    private readonly IMqttClient _mqttClient;

    public bool IsConnected => _mqttClient.IsConnected;

    public ShellyMqttWorker(
        ILogger<ShellyMqttWorker> logger,
        IConfiguration config,
        ShellyRegistryService registry,
        IHubContext<ShellyHub> hubContext)
    {
        _logger = logger;
        _config = config;
        _registry = registry;
        _hubContext = hubContext;
        _mqttClient = new MqttClientFactory().CreateMqttClient();
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        var host = _config["Mqtt:Host"] ?? "localhost";
        var port = _config.GetValue<int>("Mqtt:Port", 1883);
        var clientId = _config["Mqtt:ClientId"] ?? "shelly-cloud-hub";
        var username = _config["Mqtt:Username"];
        var password = _config["Mqtt:Password"];

        _mqttClient.ApplicationMessageReceivedAsync += async e =>
        {
            var topic = e.ApplicationMessage.Topic;
            var payload = e.ApplicationMessage.ConvertPayloadToString();

            var updated = _registry.HandleMqttMessage(topic, payload);
            if (updated is not null)
            {
                _logger.LogInformation("[MQTT] {DeviceId} | {Topic} => {Payload}", updated.DeviceId, topic, payload);
                await _hubContext.Clients.All.SendAsync("DeviceUpdated", updated, stoppingToken);
            }
        };

        var optionsBuilder = new MqttClientOptionsBuilder()
            .WithTcpServer(host, port)
            .WithClientId(clientId);

        if (!string.IsNullOrWhiteSpace(username))
            optionsBuilder.WithCredentials(username, password);

        var options = optionsBuilder.Build();

        try
        {
            while (!stoppingToken.IsCancellationRequested)
            {
                try
                {
                    if (!_mqttClient.IsConnected)
                    {
                        _logger.LogInformation("Connecting to Mosquitto at {Host}:{Port}...", host, port);
                        await _mqttClient.ConnectAsync(options, stoppingToken);
                        await SubscribeAllRegisteredDevicesAsync(stoppingToken);
                    }

                    await Task.Delay(TimeSpan.FromSeconds(5), stoppingToken);
                }
                catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
                {
                    break;
                }
                catch (Exception ex)
                {
                    _logger.LogWarning("MQTT connection error: {Message}. Retrying in 5s...", ex.Message);
                    await Task.Delay(TimeSpan.FromSeconds(5), stoppingToken);
                }
            }
        }
        finally
        {
            if (_mqttClient.IsConnected)
            {
                try
                {
                    using var disconnectCts = new CancellationTokenSource(TimeSpan.FromSeconds(3));
                    _logger.LogInformation("Gracefully disconnecting from Mosquitto...");
                    await _mqttClient.DisconnectAsync(cancellationToken: disconnectCts.Token);
                }
                catch (Exception ex)
                {
                    _logger.LogDebug("Ignored error during MQTT shutdown disconnect: {Message}", ex.Message);
                }
            }
        }
    }

    public async Task SubscribeDeviceAsync(ShellyDeviceState device, CancellationToken ct)
    {
        if (!_mqttClient.IsConnected)
            return;

        var adapter = _registry.GetAdapter(device.Generation);
        var filter = adapter.GetSubscriptionFilter(device.TopicPrefix);

        await _mqttClient.SubscribeAsync(filter, cancellationToken: ct);
        _logger.LogInformation("Subscribed to {Filter} ({DeviceId})", filter, device.DeviceId);

        if (adapter.BuildStatusRequest(device.TopicPrefix) is { } req)
        {
            await PublishAsync(req.Topic, req.Payload, MqttQualityOfServiceLevel.AtMostOnce, ct);
        }
    }

    public async Task UnsubscribeTopicAsync(string topicFilter, CancellationToken ct)
    {
        if (!_mqttClient.IsConnected)
            return;

        await _mqttClient.UnsubscribeAsync(topicFilter, ct);
        _logger.LogInformation("Unsubscribed from {Filter}", topicFilter);
    }

    public async Task<CommandResult> SendRelayCommandAsync(
        string deviceId,
        int channel,
        bool turnOn,
        CancellationToken ct)
    {
        var device = _registry.GetById(deviceId);
        if (device is null)
            return new CommandResult(CommandStatus.DeviceNotFound, $"Device '{deviceId}' is not registered.");

        if (!device.Channels.ContainsKey(channel))
            return new CommandResult(CommandStatus.InvalidChannel, $"Channel {channel} does not exist on '{deviceId}'.");

        if (!_mqttClient.IsConnected)
            return new CommandResult(CommandStatus.BrokerDisconnected, "MQTT broker is not connected.");

        _registry.RegisterPendingRemoteCommand(device.DeviceId, channel, turnOn);

        var adapter = _registry.GetAdapter(device.Generation);
        var (topic, payload) = adapter.BuildRelayCommand(device.TopicPrefix, channel, turnOn);

        await PublishAsync(topic, payload, MqttQualityOfServiceLevel.AtLeastOnce, ct);
        _logger.LogInformation("[CMD] {DeviceId} ch {Channel} => {Payload} ({Topic})",
            device.DeviceId, channel, payload, topic);

        return new CommandResult(CommandStatus.Accepted);
    }

    public async Task<bool> RefreshAllDevicesAsync(CancellationToken ct)
    {
        if (!_mqttClient.IsConnected)
            return false;

        var statusRequests = new HashSet<(string Topic, string Payload)>();
        foreach (var device in _registry.GetAll())
        {
            var adapter = _registry.GetAdapter(device.Generation);
            if (adapter.BuildStatusRequest(device.TopicPrefix) is { } req)
                statusRequests.Add(req);
        }

        foreach (var req in statusRequests)
        {
            await PublishAsync(req.Topic, req.Payload, MqttQualityOfServiceLevel.AtMostOnce, ct);
        }

        _logger.LogInformation("[CMD] Requested status refresh for {Count} topic(s)", statusRequests.Count);
        return true;
    }

    public async Task<int> TurnOffAllDevicesAsync(CancellationToken ct)
    {
        if (!_mqttClient.IsConnected)
            return 0;

        var sent = 0;
        foreach (var device in _registry.GetAll())
        {
            foreach (var channel in device.Channels.Keys.OrderBy(k => k))
            {
                var result = await SendRelayCommandAsync(device.DeviceId, channel, false, ct);
                if (result.IsSuccess)
                    sent++;
            }
        }

        _logger.LogInformation("[CMD] All-off command sent to {Count} channel(s)", sent);
        return sent;
    }

    private async Task SubscribeAllRegisteredDevicesAsync(CancellationToken ct)
    {
        var statusRequests = new HashSet<(string Topic, string Payload)>();

        foreach (var device in _registry.GetAll())
        {
            var adapter = _registry.GetAdapter(device.Generation);
            var filter = adapter.GetSubscriptionFilter(device.TopicPrefix);
            await _mqttClient.SubscribeAsync(filter, cancellationToken: ct);
            _logger.LogInformation("Subscribed to {Filter} ({DeviceId})", filter, device.DeviceId);

            if (adapter.BuildStatusRequest(device.TopicPrefix) is { } req)
                statusRequests.Add(req);
        }

        foreach (var req in statusRequests)
        {
            await PublishAsync(req.Topic, req.Payload, MqttQualityOfServiceLevel.AtMostOnce, ct);
        }
    }

    private Task PublishAsync(
        string topic,
        string payload,
        MqttQualityOfServiceLevel qos,
        CancellationToken ct)
    {
        var message = new MqttApplicationMessageBuilder()
            .WithTopic(topic)
            .WithPayload(payload)
            .WithQualityOfServiceLevel(qos)
            .Build();

        return _mqttClient.PublishAsync(message, ct);
    }

    public override void Dispose()
    {
        _mqttClient.Dispose();
        base.Dispose();
    }
}
