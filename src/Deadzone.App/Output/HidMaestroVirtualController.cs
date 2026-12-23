using Deadzone.Core.Models;
using HIDMaestro;

namespace Deadzone.App.Output;

internal sealed class HidMaestroVirtualController(HidMaestroOutputFactory factory, int slot) : IVirtualController
{
    // The input loop only takes this pad's lock. Starting or stopping a
    // different pad never holds it, even while Windows enumerates a device.
    private readonly object _sync = new();
    private HMController? _controller;
    private Dictionary<HMAxis, float>? _axes;
    private HMGamepadState _gamepadState;
    private HMAxis _leftStickX, _leftStickY, _rightStickX, _rightStickY;
    private HMAxis _leftTrigger, _rightTrigger;
    private bool _disposed;

    public bool IsInitialized { get { lock (_sync) return _axes != null; } }
    public bool IsStarted { get { lock (_sync) return _controller != null; } }
    public string ProfileName => HidMaestroOutputFactory.ProfileId;

    public void Initialize()
    {
        lock (_sync)
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            if (_axes != null) return;

            var profile = factory.Initialize();
            _leftStickX = profile.Sticks[0].XAxis;
            _leftStickY = profile.Sticks[0].YAxis;
            _rightStickX = profile.Sticks[1].XAxis;
            _rightStickY = profile.Sticks[1].YAxis;
            _leftTrigger = profile.Triggers[0].Axis;
            _rightTrigger = profile.Triggers[1].Axis;

            // Keep separate mutable reports even though the profile is shared.
            _axes = HMGamepadStateHelpers.StandardAxes(profile, .5f, .5f, .5f, .5f, 0f, 0f);
            _gamepadState = new HMGamepadState { Axes = _axes };
        }
    }

    public void Start()
    {
        lock (_sync)
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            if (_axes == null) throw new InvalidOperationException("Virtual controller is not initialized.");
            if (_controller != null) return;

            var controller = factory.Connect(slot);
            try
            {
                WriteFrame(controller, default);
                _controller = controller;
            }
            catch
            {
                controller.Dispose();
                throw;
            }
        }
    }

    public void Submit(ControllerState state)
    {
        lock (_sync)
        {
            if (_controller != null) WriteFrame(_controller, state);
        }
    }

    private void WriteFrame(HMController controller, ControllerState state)
    {
        var axes = _axes!;
        axes[_leftStickX]  = SignedToUnit(state.LeftStick.X);
        axes[_leftStickY]  = SignedToUnit(-state.LeftStick.Y);
        axes[_rightStickX] = SignedToUnit(state.RightStick.X);
        axes[_rightStickY] = SignedToUnit(-state.RightStick.Y);
        axes[_leftTrigger] = Math.Clamp(state.LeftTrigger, 0f, 1f);
        axes[_rightTrigger] = Math.Clamp(state.RightTrigger, 0f, 1f);
        _gamepadState.Buttons = ConvertButtons(state.Buttons);
        _gamepadState.Hat = ConvertDPad(state.DPad);
        controller.SubmitState(in _gamepadState);
    }

    public void Stop()
    {
        lock (_sync)
        {
            var controller = _controller;
            if (controller == null) return;
            _controller = null;

            try { WriteFrame(controller, default); }
            catch { /* A disconnected device may no longer accept a neutral report. */ }
            controller.Dispose();
        }
    }

    public void Dispose()
    {
        lock (_sync)
        {
            if (_disposed) return;
            _disposed = true;
            try { Stop(); }
            finally
            {
                _axes = null;
                _gamepadState = default;
                factory.Release(slot);
            }
        }
    }

    private static float SignedToUnit(float value)
    {
        value = Math.Clamp(value, -1.0f, 1.0f);
        return (value + 1.0f) * 0.5f;
    }

    private static HMButton ConvertButtons(ControllerButtons buttons)
    {
        HMButton result = HMButton.None;

        if ((buttons & ControllerButtons.A) != 0) result |= HMButton.A;
        if ((buttons & ControllerButtons.B) != 0) result |= HMButton.B;
        if ((buttons & ControllerButtons.X) != 0) result |= HMButton.X;
        if ((buttons & ControllerButtons.Y) != 0) result |= HMButton.Y;

        if ((buttons & ControllerButtons.LeftBumper) != 0) result |= HMButton.LeftBumper;
        if ((buttons & ControllerButtons.RightBumper) != 0) result |= HMButton.RightBumper;

        if ((buttons & ControllerButtons.View) != 0) result |= HMButton.Back;
        if ((buttons & ControllerButtons.Menu) != 0) result |= HMButton.Start;

        if ((buttons & ControllerButtons.LeftStick) != 0) result |= HMButton.LeftStick;
        if ((buttons & ControllerButtons.RightStick) != 0) result |= HMButton.RightStick;

        if ((buttons & ControllerButtons.Guide) != 0) result |= HMButton.Guide;
        if ((buttons & ControllerButtons.Share) != 0) result |= HMButton.Share;

        return result;
    }

    private static HMHat ConvertDPad(DPadDirection dpad) => dpad switch
    {
        DPadDirection.None => HMHat.None,
        DPadDirection.North => HMHat.North,
        DPadDirection.NorthEast => HMHat.NorthEast,
        DPadDirection.East => HMHat.East,
        DPadDirection.SouthEast => HMHat.SouthEast,
        DPadDirection.South => HMHat.South,
        DPadDirection.SouthWest => HMHat.SouthWest,
        DPadDirection.West => HMHat.West,
        DPadDirection.NorthWest => HMHat.NorthWest,
        _ => HMHat.None
    };
}
