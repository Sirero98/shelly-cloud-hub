using Microsoft.AspNetCore.SignalR;
using ShellyCloudHub.Api.Services;

namespace ShellyCloudHub.Api.Hubs;

public class ShellyHub : Hub
{
    private readonly ShellyRegistryService _registry;

    public ShellyHub(ShellyRegistryService registry)
    {
        _registry = registry;
    }

    public override async Task OnConnectedAsync()
    {
        await Clients.Caller.SendAsync("DevicesList", _registry.GetAll());
        await base.OnConnectedAsync();
    }
}
