using Microsoft.AspNetCore.SignalR;
using ShellyCloudHub.Api.Hubs;
using ShellyCloudHub.Api.Models;
using ShellyCloudHub.Api.Services;
using ShellyCloudHub.Api.Workers;

namespace ShellyCloudHub.Api.Endpoints;

public static class DeviceEndpoints
{
    public static WebApplication MapDeviceEndpoints(this WebApplication app)
    {
        var group = app.MapGroup("/api/devices");

        group.MapGet("/", (ShellyRegistryService registry) =>
            Results.Ok(registry.GetAll()));

        group.MapGet("/{deviceId}", (string deviceId, ShellyRegistryService registry) =>
        {
            var device = registry.GetById(deviceId);
            return device is null ? Results.NotFound() : Results.Ok(device);
        });

        group.MapPost("/", async (
            RegisterDeviceRequest request,
            ShellyRegistryService registry,
            ShellyMqttWorker worker,
            IHubContext<ShellyHub> hub,
            CancellationToken ct) =>
        {
            if (string.IsNullOrWhiteSpace(request.DeviceId) || string.IsNullOrWhiteSpace(request.Name))
            {
                return Results.BadRequest(new { error = "DeviceId and Name are required." });
            }

            var config = new ShellyDeviceConfig(
                request.DeviceId,
                request.Name,
                request.Generation,
                request.ChannelCount,
                request.TopicPrefix);

            var state = registry.RegisterDevice(config);
            await worker.SubscribeDeviceAsync(state, ct);
            await hub.Clients.All.SendAsync("DevicesList", registry.GetAll(), ct);

            return Results.Created($"/api/devices/{state.DeviceId}", state);
        });

        group.MapPut("/{deviceId}", async (
            string deviceId,
            UpdateDeviceRequest request,
            ShellyRegistryService registry,
            ShellyMqttWorker worker,
            IHubContext<ShellyHub> hub,
            CancellationToken ct) =>
        {
            if (string.IsNullOrWhiteSpace(request.Name))
                return Results.BadRequest(new { error = "Name is required." });

            var targetDeviceId = string.IsNullOrWhiteSpace(request.DeviceId)
                ? deviceId
                : request.DeviceId;

            var updatedConfig = new ShellyDeviceConfig(
                targetDeviceId,
                request.Name,
                request.Generation,
                request.ChannelCount,
                request.TopicPrefix);

            if (!registry.UpdateDevice(
                    deviceId,
                    updatedConfig,
                    out var updatedState,
                    out var oldFilter,
                    out var newFilter,
                    out var conflictError))
            {
                return conflictError is not null
                    ? Results.Conflict(new { error = conflictError })
                    : Results.NotFound();
            }

            if (updatedState is null)
                return Results.NotFound();

            if (oldFilter is not null)
                await worker.UnsubscribeTopicAsync(oldFilter, ct);

            if (newFilter is not null)
                await worker.SubscribeDeviceAsync(updatedState, ct);

            await hub.Clients.All.SendAsync("DevicesList", registry.GetAll(), ct);
            return Results.Ok(updatedState);
        });

        group.MapDelete("/{deviceId}", async (
            string deviceId,
            ShellyRegistryService registry,
            ShellyMqttWorker worker,
            IHubContext<ShellyHub> hub,
            CancellationToken ct) =>
        {
            if (!registry.RemoveDevice(deviceId, out var filter))
                return Results.NotFound();

            if (filter is not null)
                await worker.UnsubscribeTopicAsync(filter, ct);

            await hub.Clients.All.SendAsync("DevicesList", registry.GetAll(), ct);
            return Results.NoContent();
        });

        group.MapPost("/refresh", async (ShellyMqttWorker worker, CancellationToken ct) =>
        {
            var sent = await worker.RefreshAllDevicesAsync(ct);
            return sent
                ? Results.Accepted()
                : Results.Problem("MQTT broker is not connected.", statusCode: StatusCodes.Status503ServiceUnavailable);
        });

        group.MapPost("/all-off", async (ShellyMqttWorker worker, CancellationToken ct) =>
        {
            var count = await worker.TurnOffAllDevicesAsync(ct);
            return Results.Accepted(value: new { commandsSent = count });
        });

        group.MapPost("/{deviceId}/channels/{channel:int}/on", async (
            string deviceId,
            int channel,
            ShellyMqttWorker worker,
            CancellationToken ct) =>
        {
            var result = await worker.SendRelayCommandAsync(deviceId, channel, true, ct);
            return ToHttpResult(result);
        });

        group.MapPost("/{deviceId}/channels/{channel:int}/off", async (
            string deviceId,
            int channel,
            ShellyMqttWorker worker,
            CancellationToken ct) =>
        {
            var result = await worker.SendRelayCommandAsync(deviceId, channel, false, ct);
            return ToHttpResult(result);
        });

        return app;
    }

    private static IResult ToHttpResult(CommandResult result) => result.Status switch
    {
        CommandStatus.Accepted => Results.Accepted(),
        CommandStatus.DeviceNotFound => Results.Problem(result.Error, statusCode: StatusCodes.Status404NotFound),
        CommandStatus.InvalidChannel => Results.Problem(result.Error, statusCode: StatusCodes.Status400BadRequest),
        CommandStatus.BrokerDisconnected => Results.Problem(result.Error, statusCode: StatusCodes.Status503ServiceUnavailable),
        _ => Results.Problem(result.Error, statusCode: StatusCodes.Status500InternalServerError)
    };
}
