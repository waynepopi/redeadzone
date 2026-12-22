using Deadzone.Core.Models;

namespace Deadzone.Core.Processing;

public readonly record struct CalibrationResult(
    float LeftInner,
    float RightInner,
    int QuietMilliseconds,
    bool IsCalibrating);

/// <summary>
/// One per active controller, used by the input loop. Feed raw samples with a
/// monotonic clock. Learned radii are transient and remain fixed during play.
/// </summary>
public sealed class IdleCalibration
{
    private const int MaxSampleGapMs = 250;
    private const int RefreshMs = 1000;
    private const float TriggerTolerance = 0.02f;
    private const float RestTolerance = 0.02f;

    private DeadzoneSettings? _profile;
    private DeadzoneSettings _settings = DeadzoneSettings.Default;
    private float _leftInner, _rightInner;
    private bool _tracking;
    private long _startMs, _lastMs, _nextUpdateMs;
    private StickVector _leftAnchor, _rightAnchor;
    private Peak _leftPeak, _rightPeak;

    /// <summary>Forget timer and learned values on disconnect or device switch.</summary>
    public void Reset()
    {
        _profile = null;
        _tracking = false;
    }

    public CalibrationResult Update(ControllerState raw, DeadzoneSettings settings, long nowMs)
    {
        if (_profile != settings)
        {
            _profile = settings;
            _settings = settings.Normalize();
            _leftInner = _settings.LeftStickDeadzone;
            _rightInner = _settings.RightStickDeadzone;
            _tracking = false;
        }

        if (!_settings.LeftAuto && !_settings.RightAuto)
            return new(_leftInner, _rightInner, 0, false);

        float leftSquared = RadiusSquared(raw.LeftStick);
        float rightSquared = RadiusSquared(raw.RightStick);
        // A small limit should cap the correction even if the observed drift
        // exceeds it. Larger resting offsets need an explicit higher limit.
        float restRadius = Math.Max(0.15f, _settings.AutoLimit);
        if (raw.Buttons != ControllerButtons.None || raw.DPad != DPadDirection.None ||
            !(Math.Abs(raw.LeftTrigger) <= TriggerTolerance && Math.Abs(raw.RightTrigger) <= TriggerTolerance &&
              leftSquared <= restRadius * restRadius && rightSquared <= restRadius * restRadius))
        {
            _tracking = false;
            return new(_leftInner, _rightInner, 0, false);
        }

        // Compare to fixed anchors to catch slow intentional movements that
        // would pass a frame-to-frame velocity check.
        int delayMs = _settings.IdleSeconds * 1000;
        if (!_tracking || nowMs < _lastMs || nowMs - _lastMs > MaxSampleGapMs ||
            Moved(raw.LeftStick, _leftAnchor) || Moved(raw.RightStick, _rightAnchor))
        {
            _tracking = true;
            _startMs = nowMs;
            _nextUpdateMs = nowMs + delayMs;
            _leftAnchor = raw.LeftStick;
            _rightAnchor = raw.RightStick;
            _leftPeak = _rightPeak = default;
        }

        _lastMs = nowMs;
        _leftPeak.Observe(leftSquared);
        _rightPeak.Observe(rightSquared);
        if (nowMs >= _nextUpdateMs)
        {
            if (_settings.LeftAuto)
                _leftInner = Adjust(_leftInner, _leftPeak, _settings.LeftStickDeadzone, _settings.LeftOuterDeadzone);
            if (_settings.RightAuto)
                _rightInner = Adjust(_rightInner, _rightPeak, _settings.RightStickDeadzone, _settings.RightOuterDeadzone);

            _nextUpdateMs = nowMs + RefreshMs;
            _leftPeak = _rightPeak = default;
        }

        int elapsed = (int)Math.Min(delayMs, nowMs - _startMs);
        return new(_leftInner, _rightInner, elapsed, elapsed == delayMs);
    }

    private float Adjust(float current, Peak peak, float manual, float outer)
    {
        float ceiling = Math.Min(_settings.AutoLimit, 0.99f - outer);
        float suggested = DeadzoneSuggestion.Calculate(MathF.Sqrt(peak.RepeatedSquared));
        float target = Math.Max(manual, Math.Min(ceiling, suggested));
        // Suppress confirmed drift immediately. Recover sensitivity by at
        // most one percentage point per window as the resting radius drops.
        return Math.Max(target, current - 0.01f);
    }

    private static float RadiusSquared(StickVector stick) => stick.X * stick.X + stick.Y * stick.Y;

    private static bool Moved(StickVector stick, StickVector anchor) =>
        RadiusSquared(new(stick.X - anchor.X, stick.Y - anchor.Y)) > RestTolerance * RestTolerance;

    // Use the second largest radius to reject a single noisy sample. Storing
    // only two squared radii keeps the input loop allocation-free.
    private struct Peak
    {
        private float _maximum;
        public float RepeatedSquared { get; private set; }

        public void Observe(float squared)
        {
            RepeatedSquared = Math.Max(RepeatedSquared, Math.Min(_maximum, squared));
            _maximum = Math.Max(_maximum, squared);
        }
    }
}
