using System;
using Deadzone.Core.Models;

namespace Deadzone.Core.Processing;

/// <summary>Validated stick thresholds that can be reused until the profile or drift changes.</summary>
public readonly struct RadialDeadzone
{
    private readonly float _inner, _outer, _fullTravel, _range;

    public RadialDeadzone(float inner, float outer)
    {
        _inner = DeadzoneSettings.ClampInner(inner);
        _outer = DeadzoneSettings.ClampOuter(_inner, outer);
        _fullTravel = 1f - _outer;
        _range = _fullTravel - _inner;
    }

    public StickVector Apply(StickVector input)
    {
        if (!float.IsFinite(input.X) || !float.IsFinite(input.Y) || _inner >= 1f)
            return default;

        if (_inner == 0f && _outer == 0f)
            return input;

        float x = input.X;
        float y = input.Y;
        float magnitude = MathF.Sqrt(x * x + y * y);
        if (magnitude <= _inner || magnitude <= float.Epsilon)
            return default;

        // Preserve the original square corner behavior for inner-only profiles.
        // When outer correction is on, cap the radius before restoring direction.
        float outputRadius = _outer > 0f && magnitude >= _fullTravel
            ? 1f
            : (magnitude - _inner) / _range;
        float scale = outputRadius / magnitude;
        return new(Math.Clamp(x * scale, -1f, 1f), Math.Clamp(y * scale, -1f, 1f));
    }
}

public static class DeadzoneProcessor
{
    public static StickVector ApplyRadial(StickVector input, float deadzone, float outerDeadzone = 0f) =>
        new RadialDeadzone(deadzone, outerDeadzone).Apply(input);

    public static ControllerState Apply(ControllerState state, DeadzoneSettings settings) =>
        Apply(state, settings, new(settings.LeftStickDeadzone, settings.RightStickDeadzone, 0, false));

    public static ControllerState Apply(ControllerState state, DeadzoneSettings settings,
        CalibrationResult calibration) => state with
    {
        LeftStick = ApplyRadial(state.LeftStick, calibration.LeftInner, settings.LeftOuterDeadzone),
        RightStick = ApplyRadial(state.RightStick, calibration.RightInner, settings.RightOuterDeadzone)
    };
}
