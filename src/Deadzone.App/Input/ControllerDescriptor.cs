namespace Deadzone.App.Input;

/// <summary>
/// InstanceId routes live input; only a reliable Key can identify a device across
/// connections. ModelKey groups identical pads and preserves legacy profile keys.
/// </summary>
public sealed record ControllerDescriptor(
    string Key,
    string DisplayName,
    uint InstanceId,
    bool IsReliableIdentity,
    bool IsConnected,
    string ConnectionLabel = "Connected",
    string? ModelKey = null);
