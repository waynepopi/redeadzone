namespace Deadzone.Core.Models;

public sealed record DeadzoneSettings(
    float LeftStickDeadzone,
    float RightStickDeadzone,
    float LeftOuterDeadzone = 0f,
    float RightOuterDeadzone = 0f,
    bool LeftAuto = false,
    bool RightAuto = false,
    int IdleSeconds = 8,
    float AutoLimit = 0.15f)
{
    public static DeadzoneSettings Default { get; }
        = new(0.08f, 0.08f);

    // A full inner deadzone intentionally disables a stick. Otherwise leave
    // at least one percentage point of usable travel between the two zones.
    public static float MaximumOuter(float inner) => Math.Max(0f, 0.99f - inner);

    internal static float ClampInner(float inner) =>
        float.IsFinite(inner) ? Math.Clamp(inner, 0f, 1f) : 0.08f;

    internal static float ClampOuter(float inner, float outer) =>
        float.IsFinite(outer) ? Math.Clamp(outer, 0f, MaximumOuter(inner)) : 0f;

    public DeadzoneSettings Normalize()
    {
        float left = ClampInner(LeftStickDeadzone);
        float right = ClampInner(RightStickDeadzone);
        float leftOuter = ClampOuter(left, LeftOuterDeadzone);
        float rightOuter = ClampOuter(right, RightOuterDeadzone);
        int idle = Math.Clamp(IdleSeconds, 5, 10);
        float limit = float.IsFinite(AutoLimit) ? Math.Clamp(AutoLimit, 0.01f, 0.30f) : 0.15f;

        if (left == LeftStickDeadzone && right == RightStickDeadzone &&
            leftOuter == LeftOuterDeadzone && rightOuter == RightOuterDeadzone &&
            idle == IdleSeconds && limit == AutoLimit)
            return this;

        return new(left, right, leftOuter, rightOuter, LeftAuto, RightAuto, idle, limit);
    }
}
