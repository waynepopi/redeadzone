using Deadzone.Core.Models;
using Deadzone.Core.Processing;
using Xunit;

namespace Deadzone.Core.Tests;

public class IdleCalibrationTests
{
    private readonly IdleCalibration _auto = new();
    private static readonly DeadzoneSettings Both = new(0.03f, 0.02f, LeftAuto: true, RightAuto: true);
    private static readonly ControllerState Rest = new()
    {
        LeftStick = new(0.06f, -0.08f),
        RightStick = new(-0.04f, 0)
    };

    private CalibrationResult Observe(ControllerState state, int from, int to, DeadzoneSettings? settings = null)
    {
        CalibrationResult result = default;
        for (int t = from; t <= to; t += 100)
            result = _auto.Update(state, settings ?? Both, t);
        return result;
    }

    [Theory]
    [InlineData(5)]
    [InlineData(8)]
    [InlineData(10)]
    public void RequiresFullIdleWindowThenAdjustsBothSticks(int seconds)
    {
        int duration = seconds * 1000;
        var profile = Both with { IdleSeconds = seconds };
        var waiting = Observe(Rest, 0, duration - 100, profile);
        Assert.Equal(new CalibrationResult(0.03f, 0.02f, duration - 100, false), waiting);
        var active = _auto.Update(Rest, profile, duration);
        Assert.Equal(new CalibrationResult(0.11f, 0.05f, duration, true), active);
        Assert.Equal(default, DeadzoneProcessor.Apply(Rest, profile, active));
    }

    [Fact]
    public void ManualSticksRemainFixedAndWithNoAutoThereIsNoTimer()
    {
        var leftOnly = Both with { RightAuto = false };
        var result = Observe(Rest, 0, 9000, leftOnly);
        Assert.Equal(0.11f, result.LeftInner);
        Assert.Equal(0.02f, result.RightInner);
        Assert.Equal(new CalibrationResult(0.08f, 0.08f, 0, false),
            Observe(Rest, 9100, 18000, DeadzoneSettings.Default));
    }

    [Fact]
    public void ActiveInputOnEitherSideSuspendsWholeControllerAndPreservesLearnedValues()
    {
        ControllerState[] interruptions =
        [
            new() { LeftStick = new(0.16f, 0) },
            new() { RightStick = new(-0.8f, 0) },
            new() { LeftTrigger = 0.05f },
            new() { RightTrigger = 0.5f },
            new() { Buttons = ControllerButtons.Share },
            new() { DPad = DPadDirection.NorthWest },
            new() { LeftStick = new(float.NaN, 0) }
        ];
        foreach (var state in interruptions)
        {
            _auto.Reset();
            var learned = Observe(Rest, 0, 8000);
            var paused = learned with { QuietMilliseconds = 0, IsCalibrating = false };
            Assert.Equal(paused, _auto.Update(state, Both, 8100));
            Assert.Equal(paused, Observe(state, 8200, 19100));
            Assert.Equal(paused, _auto.Update(default, Both, 19200));
            Assert.False(Observe(default, 19300, 27100).IsCalibrating);
        }
    }

    [Fact]
    public void SlowStickMovementCannotAccumulateIdleTime()
    {
        for (int i = 0; i <= 100; i++)
        {
            var drift = new ControllerState { RightStick = new(0.001f * i, 0) };
            var result = _auto.Update(drift, Both, i * 100);
            Assert.False(result.IsCalibrating);
            Assert.Equal(Both.LeftStickDeadzone, result.LeftInner);
        }
    }

    [Fact]
    public void MinorNoiseQualifiesAndASingleHighSampleIsIgnored()
    {
        for (int i = 0; i < 80; i++)
        {
            var noisy = Rest with { RightStick = new(i % 2 == 0 ? -0.04f : -0.039f, 0), LeftTrigger = 0.005f };
            _auto.Update(noisy, Both, i * 100);
        }
        var spike = Rest with { RightStick = new(-0.059f, 0) };
        var result = _auto.Update(spike, Both, 8000);
        Assert.True(result.IsCalibrating);
        Assert.Equal(0.05f, result.RightInner);
        Assert.Equal(0.05f, Observe(Rest, 8100, 9000).RightInner);
    }

    [Fact]
    public void QuietDriftCanIncreaseThenShrinkGraduallyWithoutFallingBelowManualFloor()
    {
        var learned = Observe(Rest, 0, 8000);
        var shifted = Rest with { RightStick = new(-0.055f, 0) };
        Assert.Equal(learned, Observe(shifted, 8100, 8900));
        Assert.Equal(0.07f, _auto.Update(shifted, Both, 9000).RightInner);
        Assert.Equal(0.06f, Observe(Rest, 9100, 10000).RightInner, 0.00001f);
        Assert.Equal(0.05f, Observe(Rest, 10100, 11000).RightInner, 0.00001f);

        // A large shift resets the quiet window before learning resumes.
        Assert.False(Observe(default, 11100, 19000).IsCalibrating);
        var centered = Observe(default, 19100, 30000);
        Assert.Equal(Both.LeftStickDeadzone, centered.LeftInner);
        Assert.Equal(Both.RightStickDeadzone, centered.RightInner);
    }

    [Fact]
    public void RespectsManualFloorAutomaticCeilingAndReservedOuterTravel()
    {
        var profile = Both with { AutoLimit = 0.09f, RightStickDeadzone = 0.25f };
        var result = Observe(Rest, 0, 8000, profile);
        Assert.Equal(0.09f, result.LeftInner);
        Assert.Equal(0.25f, result.RightInner);
        var limited = Both with { LeftOuterDeadzone = 0.93f, RightStickDeadzone = 1f };
        result = Observe(Rest, 8100, 16100, limited);
        Assert.Equal(0.06f, result.LeftInner, 0.00001f);
        Assert.Equal(1f, result.RightInner);
    }

    [Fact]
    public void ResetAndProfileChangeDropTransientStateButEqualProfilesKeepTheTimer()
    {
        Observe(Rest, 0, 7900);
        Assert.True(_auto.Update(Rest, Both with { }, 8000).IsCalibrating);
        _auto.Reset();
        Assert.Equal(new CalibrationResult(0.03f, 0.02f, 0, false), _auto.Update(Rest, Both, 8100));
        Observe(Rest, 8200, 16100);
        var changed = Both with { LeftStickDeadzone = 0.07f };
        Assert.Equal(new CalibrationResult(0.07f, 0.02f, 0, false), _auto.Update(Rest, changed, 16200));
    }

    [Fact]
    public void SuspendedOrReversedClockCannotCompleteIdleWindow()
    {
        Observe(Rest, 500, 8400);
        Assert.Equal(0, _auto.Update(Rest, Both, 8800).QuietMilliseconds);
        Assert.Equal(0, _auto.Update(Rest, Both, 500).QuietMilliseconds);
        Assert.False(Observe(Rest, 600, 8400).IsCalibrating);
    }

    [Fact]
    public void ProcessingAtPollingRateDoesNotAllocatePerFrame()
    {
        var profile = Both with { LeftOuterDeadzone = 0.10f, RightOuterDeadzone = 0.15f };
        var moving = Rest with { RightStick = new(0.72f, 0.54f) };
        var calibration = _auto.Update(Rest, profile, 0);
        var output = DeadzoneProcessor.Apply(Rest, profile, calibration);
        long before = GC.GetAllocatedBytesForCurrentThread();
        for (int t = 4; t <= 40_000; t += 4)
        {
            var raw = t < 20_000 ? Rest : moving;
            calibration = _auto.Update(raw, profile, t);
            output = DeadzoneProcessor.Apply(raw, profile, calibration);
        }
        long allocated = GC.GetAllocatedBytesForCurrentThread() - before;
        Assert.Equal(0L, allocated);
        Assert.Equal(0.8f, output.RightStick.X, 0.00001f);
        Assert.Equal(0f, output.LeftStick.X);
    }
}
