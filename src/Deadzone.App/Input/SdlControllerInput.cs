using Deadzone.Core.Models;
using SDL;
using static SDL.SDL3;

namespace Deadzone.App.Input;

/// <summary>
/// All pads share a single SDL lifetime. An instance ID identifies one connection
/// only. A refresh never closes an existing, connected handle.
/// </summary>
public sealed unsafe class SdlControllerInput : IControllerInput
{
    private sealed record Pad(IntPtr Handle, string Name, string ModelKey, string? SerialKey);
    private readonly object _sync = new();
    private readonly Dictionary<uint, Pad> _pads = new();
    private readonly ControllerIdentity _identity = new();
    private bool _checkDuplicates;
    private bool _initialized;
    private bool _outputActive;
    private long _admitOpaqueAfter;
    private volatile bool _hasDeferredDevices;
    public bool HasDeferredDevices => _hasDeferredDevices;

    public void Initialize()
    {
        lock (_sync)
        {
            if (_initialized) return;
            SDL_SetHint(SDL_HINT_JOYSTICK_ALLOW_BACKGROUND_EVENTS, "1");
            if (!SDL_Init(SDL_InitFlags.SDL_INIT_GAMEPAD))
                throw new InvalidOperationException($"SDL gamepad initialization failed: {GetSdlError()}");

            // This application polls, so do not grow an unconsumed SDL event queue.
            SDL_SetGamepadEventsEnabled(false);
            SDL_SetJoystickEventsEnabled(false);
            _initialized = true;
        }
    }

    public void SetOutputActive(bool active)
    {
        lock (_sync)
        {
            if (_outputActive && !active)
                _admitOpaqueAfter = Environment.TickCount64 + 1500;
            _outputActive = active;
        }
    }

    public void Update()
    {
        lock (_sync)
        {
            // Update all devices once per tick. SDL_PumpEvents requires the main
            // thread, whereas this manual update can run on the polling thread.
            if (_initialized) SDL_UpdateGamepads();
        }
    }

    public IReadOnlyList<ControllerDescriptor> EnumerateControllers()
    {
        lock (_sync)
        {
            if (!_initialized) return Array.Empty<ControllerDescriptor>();

            int count = 0;
            var ids = SDL_GetGamepads(&count);
            if (ids == null)
                throw new InvalidOperationException($"SDL gamepad enumeration failed: {GetSdlError()}");

            try
            {
                // A transient omission from GetGamepads must not stop another pad.
                // Dictionary.Remove during enumeration is supported on .NET Core 3+.
                foreach (var pair in _pads)
                    if (!SDL_GamepadConnected((SDL_Gamepad*)pair.Value.Handle)) Close(pair.Key);

                bool deferred = false;
                bool? opaqueAllowed = null;
                for (int i = 0; i < count; ++i)
                {
                    uint id = (uint)ids[i];
                    if (_pads.ContainsKey(id)) continue;

                    var origin = WindowsControllerOrigin.Identify(SDL_GetGamepadPathForID(ids[i]));
                    if (origin == WindowsControllerOrigin.Origin.Virtual) continue;
                    if (origin == WindowsControllerOrigin.Origin.Unknown)
                    {
                        opaqueAllowed ??= !_outputActive && Environment.TickCount64 >= _admitOpaqueAfter
                            && WindowsControllerOrigin.CanAdmitOpaqueDevices();
                        if (!opaqueAllowed.Value)
                        {
                            deferred = true;
                            continue;
                        }
                    }
                    Open(ids[i]);
                }
                _hasDeferredDevices = deferred;
                // Serial keys are fixed for each open handle. A disconnect cannot
                // create a collision or make an already ambiguous key trustworthy.
                if (_checkDuplicates)
                {
                    _identity.RejectDuplicates(_pads.Values.Select(p => p.SerialKey));
                    _checkDuplicates = false;
                }
                if (_pads.Count == 0) return Array.Empty<ControllerDescriptor>();
                var result = new List<ControllerDescriptor>(_pads.Count);
                foreach (var (id, pad) in _pads)
                {
                    bool reliable = _identity.IsReliable(pad.SerialKey);
                    string label = SDL_GetGamepadConnectionState((SDL_Gamepad*)pad.Handle) switch
                    {
                        SDL_JoystickConnectionState.SDL_JOYSTICK_CONNECTION_WIRED => "USB",
                        SDL_JoystickConnectionState.SDL_JOYSTICK_CONNECTION_WIRELESS => "Wireless",
                        _ => "Connected"
                    };
                    // Preserve a rejected digest so the profile store can remember
                    // that this key was ambiguous even after a process restart.
                    result.Add(new ControllerDescriptor(pad.SerialKey ?? pad.ModelKey,
                        pad.Name, id, reliable, true, label, pad.ModelKey));
                }
                return result;
            }
            finally { SDL_free(ids); }
        }
    }

    private void Open(SDL_JoystickID id)
    {
        SDL_Gamepad* handle = SDL_OpenGamepad(id);
        if (handle == null) return; // Disappeared or busy. Retry on the next scan.
        try
        {
            if (!SDL_GamepadConnected(handle)) return;
            // A backend may only report a path after a successful open.
            string? path = SDL_GetGamepadPath(handle);
            if (WindowsControllerOrigin.Identify(path) == WindowsControllerOrigin.Origin.Virtual) return;

            string? sourceName = SDL_GetGamepadNameForID(id);
            string name = string.IsNullOrWhiteSpace(sourceName) ? "Gamepad" : sourceName.Trim();
            var guid = SDL_GetGamepadGUIDForID(id);
            string guidHex = Convert.ToHexString(new ReadOnlySpan<byte>(&guid, sizeof(SDL_GUID)));
            ushort vendor = SDL_GetGamepadVendorForID(id);
            ushort product = SDL_GetGamepadProductForID(id);
            ushort version = SDL_GetGamepadProductVersionForID(id);
            string model = $"pad:{guidHex}_{vendor:X4}_{product:X4}_{version:X4}_{name}";
            string? serialKey = ControllerIdentity.SerialKey(model, SDL_GetGamepadSerial(handle));
            _pads.Add((uint)id, new Pad((IntPtr)handle, name, model, serialKey));
            if (serialKey != null) _checkDuplicates = true;
            handle = null; // The dictionary now owns this reference.
        }
        finally
        {
            if (handle != null) SDL_CloseGamepad(handle);
        }
    }

    private void Close(uint id)
    {
        if (_pads.Remove(id, out var pad)) SDL_CloseGamepad((SDL_Gamepad*)pad.Handle);
    }

    public void Dispose()
    {
        lock (_sync)
        {
            if (!_initialized) return;
            foreach (var pad in _pads.Values) SDL_CloseGamepad((SDL_Gamepad*)pad.Handle);
            _pads.Clear();
            _hasDeferredDevices = false;
            SDL_QuitSubSystem(SDL_InitFlags.SDL_INIT_GAMEPAD);
            _initialized = false;
        }
    }

    public bool TryRead(uint instanceId, out ControllerState state)
    {
        state = default;
        lock (_sync)
        {
            if (!_pads.TryGetValue(instanceId, out var opened)) return false;
            var pad = (SDL_Gamepad*)opened.Handle;
            if (!SDL_GamepadConnected(pad))
            {
                Close(instanceId);
                return false;
            }

            short rawLeftX = SDL_GetGamepadAxis(pad, SDL_GamepadAxis.SDL_GAMEPAD_AXIS_LEFTX);
            short rawLeftY = SDL_GetGamepadAxis(pad, SDL_GamepadAxis.SDL_GAMEPAD_AXIS_LEFTY);
            short rawRightX = SDL_GetGamepadAxis(pad, SDL_GamepadAxis.SDL_GAMEPAD_AXIS_RIGHTX);
            short rawRightY = SDL_GetGamepadAxis(pad, SDL_GamepadAxis.SDL_GAMEPAD_AXIS_RIGHTY);

            short rawLT = SDL_GetGamepadAxis(pad, SDL_GamepadAxis.SDL_GAMEPAD_AXIS_LEFT_TRIGGER);
            short rawRT = SDL_GetGamepadAxis(pad, SDL_GamepadAxis.SDL_GAMEPAD_AXIS_RIGHT_TRIGGER);

            float leftX = NormalizeStick(rawLeftX);
            float leftY = -NormalizeStick(rawLeftY);
            float rightX = NormalizeStick(rawRightX);
            float rightY = -NormalizeStick(rawRightY);

            float leftTrigger = NormalizeTrigger(rawLT);
            float rightTrigger = NormalizeTrigger(rawRT);

            ControllerButtons buttons = ControllerButtons.None;

            if (SDL_GetGamepadButton(pad, SDL_GamepadButton.SDL_GAMEPAD_BUTTON_SOUTH))
                buttons |= ControllerButtons.A;
            if (SDL_GetGamepadButton(pad, SDL_GamepadButton.SDL_GAMEPAD_BUTTON_EAST))
                buttons |= ControllerButtons.B;
            if (SDL_GetGamepadButton(pad, SDL_GamepadButton.SDL_GAMEPAD_BUTTON_WEST))
                buttons |= ControllerButtons.X;
            if (SDL_GetGamepadButton(pad, SDL_GamepadButton.SDL_GAMEPAD_BUTTON_NORTH))
                buttons |= ControllerButtons.Y;

            if (SDL_GetGamepadButton(pad, SDL_GamepadButton.SDL_GAMEPAD_BUTTON_LEFT_SHOULDER))
                buttons |= ControllerButtons.LeftBumper;
            if (SDL_GetGamepadButton(pad, SDL_GamepadButton.SDL_GAMEPAD_BUTTON_RIGHT_SHOULDER))
                buttons |= ControllerButtons.RightBumper;

            if (SDL_GetGamepadButton(pad, SDL_GamepadButton.SDL_GAMEPAD_BUTTON_BACK))
                buttons |= ControllerButtons.View;
            if (SDL_GetGamepadButton(pad, SDL_GamepadButton.SDL_GAMEPAD_BUTTON_START))
                buttons |= ControllerButtons.Menu;

            if (SDL_GetGamepadButton(pad, SDL_GamepadButton.SDL_GAMEPAD_BUTTON_LEFT_STICK))
                buttons |= ControllerButtons.LeftStick;
            if (SDL_GetGamepadButton(pad, SDL_GamepadButton.SDL_GAMEPAD_BUTTON_RIGHT_STICK))
                buttons |= ControllerButtons.RightStick;

            // Unmapped buttons read as false. Probe the current mapping directly,
            // just like the face buttons, without a second lookup per poll.
            if (SDL_GetGamepadButton(pad, SDL_GamepadButton.SDL_GAMEPAD_BUTTON_GUIDE))
                buttons |= ControllerButtons.Guide;
            if (SDL_GetGamepadButton(pad, SDL_GamepadButton.SDL_GAMEPAD_BUTTON_MISC1))
                buttons |= ControllerButtons.Share;

            bool dpadUp = SDL_GetGamepadButton(pad, SDL_GamepadButton.SDL_GAMEPAD_BUTTON_DPAD_UP);
            bool dpadDown = SDL_GetGamepadButton(pad, SDL_GamepadButton.SDL_GAMEPAD_BUTTON_DPAD_DOWN);
            bool dpadLeft = SDL_GetGamepadButton(pad, SDL_GamepadButton.SDL_GAMEPAD_BUTTON_DPAD_LEFT);
            bool dpadRight = SDL_GetGamepadButton(pad, SDL_GamepadButton.SDL_GAMEPAD_BUTTON_DPAD_RIGHT);

            DPadDirection dpad = ResolveDPad(dpadUp, dpadDown, dpadLeft, dpadRight);

            state = new ControllerState(
                LeftStick: new StickVector(leftX, leftY),
                RightStick: new StickVector(rightX, rightY),
                LeftTrigger: leftTrigger,
                RightTrigger: rightTrigger,
                Buttons: buttons,
                DPad: dpad);

            return true;
        }
    }

    private static float NormalizeStick(short value)
    {
        float normalized =
            value < 0
                ? value / 32768f
                : value / 32767f;

        return Math.Clamp(
            normalized,
            -1f,
            1f);
    }

    private static float NormalizeTrigger(short value)
    {
        return Math.Clamp(
            value / 32767f,
            0f,
            1f);
    }

    private static DPadDirection ResolveDPad(bool up, bool down, bool left, bool right)
    {
        if (up && down)
            return DPadDirection.None;
        if (left && right)
            return DPadDirection.None;

        if (up && right)
            return DPadDirection.NorthEast;
        if (up && left)
            return DPadDirection.NorthWest;
        if (down && right)
            return DPadDirection.SouthEast;
        if (down && left)
            return DPadDirection.SouthWest;

        if (up)
            return DPadDirection.North;
        if (down)
            return DPadDirection.South;
        if (right)
            return DPadDirection.East;
        if (left)
            return DPadDirection.West;

        return DPadDirection.None;
    }

    private static string GetSdlError()
    {
        return SDL_GetError() ?? "Unknown SDL error";
    }
}
