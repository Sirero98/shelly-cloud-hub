using System.Text.Json.Serialization;
using ShellyCloudHub.Api.Endpoints;
using ShellyCloudHub.Api.Hubs;
using ShellyCloudHub.Api.Protocols;
using ShellyCloudHub.Api.Services;
using ShellyCloudHub.Api.Workers;

var builder = WebApplication.CreateBuilder(args);

builder.Services.ConfigureHttpJsonOptions(options =>
    options.SerializerOptions.Converters.Add(new JsonStringEnumConverter()));

// Protocol adapters (Gen1 & Gen2/Gen3)
builder.Services.AddSingleton<IShellyProtocolAdapter, ShellyGen1Adapter>();
builder.Services.AddSingleton<IShellyProtocolAdapter, ShellyGen2Adapter>();

// Device persistence, in-memory registry & MQTT background worker
builder.Services.AddSingleton<DeviceConfigStore>();
builder.Services.AddSingleton<ShellyRegistryService>();
builder.Services.AddSingleton<ShellyMqttWorker>();
builder.Services.AddHostedService(sp => sp.GetRequiredService<ShellyMqttWorker>());

builder.Services.AddSignalR()
    .AddJsonProtocol(options =>
        options.PayloadSerializerOptions.Converters.Add(new JsonStringEnumConverter()));

var app = builder.Build();

app.UseDefaultFiles();
app.UseStaticFiles();

app.MapGet("/health/live", () => Results.Ok(new { status = "Healthy" }));
app.MapGet("/health/ready", (ShellyMqttWorker worker) =>
    worker.IsConnected
        ? Results.Ok(new { status = "Healthy", mqtt = "Connected" })
        : Results.Json(
            new { status = "Unhealthy", mqtt = "Disconnected" },
            statusCode: StatusCodes.Status503ServiceUnavailable));

app.MapHub<ShellyHub>("/hubs/shelly");
app.MapDeviceEndpoints();

if (!app.Environment.IsDevelopment() && !string.IsNullOrWhiteSpace(app.Configuration["ASPNETCORE_HTTPS_PORT"]))
    app.UseHttpsRedirection();

app.Run();
