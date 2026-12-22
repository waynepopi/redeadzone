using System;
using Deadzone.Core.Models;

namespace Deadzone.Core.Processing;

public static class DeadzoneProcessor
{
    public static StickVector ApplyRadial(
        StickVector input,
        float deadzone,
        float outerDeadzone = 0f)
    {
        deadzone = DeadzoneSettings.ClampInner(deadzone);
        outerDeadzone = DeadzoneSettings.ClampOuter(deadzone, outerDeadzone);

        if (!float.IsFinite(input.X) || !float.IsFinite(input.Y) || deadzone >= 1f)
            return default;

        if (deadzone == 0f && outerDeadzone == 0f)
            return input;

        float x = input.X;
        float y = input.Y;
        float magnitude = MathF.Sqrt(x * x + y * y);
        if (magnitude <= deadzone || magnitude <= float.Epsilon)
            return default;

        // Preserve the original square corner behavior for inner-only profiles.
        // When outer correction is on, cap the radius before restoring direction.
        float fullTravel = 1f - outerDeadzone;
        float outputRadius = outerDeadzone > 0f && magnitude >= fullTravel
            ? 1f
            : (magnitude - deadzone) / (fullTravel - deadzone);
        float scale = outputRadius / magnitude;
        return new(Math.Clamp(x * scale, -1f, 1f), Math.Clamp(y * scale, -1f, 1f));
    }

    public static ControllerState Apply(ControllerState state, DeadzoneSettings settings) =>
        Apply(state, settings, new(settings.LeftStickDeadzone, settings.RightStickDeadzone, 0, false));

    public static ControllerState Apply(ControllerState state, DeadzoneSettings settings,
        CalibrationResult calibration) => state with
    {
        LeftStick = ApplyRadial(state.LeftStick, calibration.LeftInner, settings.LeftOuterDeadzone),
        RightStick = ApplyRadial(state.RightStick, calibration.RightInner, settings.RightOuterDeadzone)
    };
}
