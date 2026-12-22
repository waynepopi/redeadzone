using Deadzone.Core.Models;

namespace Deadzone.App.Settings;

/// <summary>A saved profile contains the user's settings, never transient drift estimates.</summary>
public sealed class ControllerDeadzoneSettings
{
    public string DisplayName { get; init; } = string.Empty;
    public float LeftStickDeadzone  { get; init; } = DeadzoneSettings.Default.LeftStickDeadzone;
    public float RightStickDeadzone { get; init; } = DeadzoneSettings.Default.RightStickDeadzone;
    public float LeftOuterDeadzone  { get; init; }
    public float RightOuterDeadzone { get; init; }
    public bool LeftAuto  { get; init; }
    public bool RightAuto { get; init; }
    public int IdleSeconds { get; init; } = DeadzoneSettings.Default.IdleSeconds;
    public float AutoLimit { get; init; } = DeadzoneSettings.Default.AutoLimit;

    public DeadzoneSettings ToSettings() => new DeadzoneSettings(
        LeftStickDeadzone, RightStickDeadzone, LeftOuterDeadzone, RightOuterDeadzone,
        LeftAuto, RightAuto, IdleSeconds, AutoLimit).Normalize();

    public static ControllerDeadzoneSettings FromSettings(string displayName, DeadzoneSettings settings)
    {
        var profile = settings.Normalize();
        return new ControllerDeadzoneSettings
        {
            DisplayName = displayName,
            LeftStickDeadzone = profile.LeftStickDeadzone,
            RightStickDeadzone = profile.RightStickDeadzone,
            LeftOuterDeadzone = profile.LeftOuterDeadzone,
            RightOuterDeadzone = profile.RightOuterDeadzone,
            LeftAuto = profile.LeftAuto,
            RightAuto = profile.RightAuto,
            IdleSeconds = profile.IdleSeconds,
            AutoLimit = profile.AutoLimit
        };
    }
}
