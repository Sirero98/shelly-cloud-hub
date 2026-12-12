namespace ShellyCloudHub.Api.Models;

public enum CommandStatus
{
    Accepted,
    DeviceNotFound,
    InvalidChannel,
    BrokerDisconnected
}

public record CommandResult(CommandStatus Status, string? Error = null)
{
    public bool IsSuccess => Status == CommandStatus.Accepted;
}
