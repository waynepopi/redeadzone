using Deadzone.Core.Models;

namespace Deadzone.App.Input;

public interface IControllerInput : IDisposable
{
    void Initialize();
    IReadOnlyList<ControllerDescriptor> EnumerateControllers();
    void Update();
    bool TryRead(uint instanceId, out ControllerState state);

    // Backends without feedback paths (e.g. tests) can ignore the discovery guard.
    void SetOutputActive(bool active) { }
    bool HasDeferredDevices => false;
}
