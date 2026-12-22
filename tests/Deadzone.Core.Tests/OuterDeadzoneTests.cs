using Deadzone.Core.Models;
using Deadzone.Core.Processing;
using Xunit;

namespace Deadzone.Core.Tests;

public class OuterDeadzoneTests
{
    private const float Tolerance = 0.00001f;

    [Theory]
    [InlineData(0f, 0f)]
    [InlineData(0.08f, 0f)]
    [InlineData(0.49f, 0.5f)]
    [InlineData(-0.49f, -0.5f)]
    [InlineData(0.90f, 1f)]
    [InlineData(-0.97f, -1f)]
    [InlineData(1f, 1f)]
    public void InnerAndOuterMapTheRemainingTravelLinearly(float x, float expected)
    {
        var result = DeadzoneProcessor.ApplyRadial(new(x, 0), 0.08f, 0.10f);
        Assert.Equal(expected, result.X, Tolerance);
        Assert.Equal(0, result.Y);
    }

    [Fact]
    public void OuterOnlyPreservesDirectionAcrossSaturation()
    {
        foreach (var input in new StickVector[] { new(-0.54f, 0.72f), new(-0.6f, 0.8f), new(-0.75f, 1f) })
        {
            var result = DeadzoneProcessor.ApplyRadial(input, 0, 0.10f);
            Assert.Equal(-0.6f, result.X, Tolerance);
            Assert.Equal(0.8f, result.Y, Tolerance);
        }
        Assert.Equal(default, DeadzoneProcessor.ApplyRadial(default, 0f, 0.10f));
        Assert.Equal(0.5f, DeadzoneProcessor.ApplyRadial(new(0, 0.45f), 0, 0.10f).Y, Tolerance);
    }

    [Fact]
    public void LegacyProfilesPreserveSquareCorners()
    {
        var corner = new StickVector(1, -1);
        var raw = new ControllerState { LeftStick = corner, RightStick = corner };
        Assert.Equal(raw, DeadzoneProcessor.Apply(raw, new(0, 0.08f)));
        Assert.Equal(corner, DeadzoneProcessor.ApplyRadial(corner, 0.08f, -1f));
    }

    [Fact]
    public void EachStickUsesItsOwnOuterCorrectionAndOtherControlsPassThrough()
    {
        var raw = new ControllerState(new(0, -0.8f), new(0, 0.8f), 0.5f, 0.9f,
            ControllerButtons.B, DPadDirection.East);
        var result = DeadzoneProcessor.Apply(raw, new(0.1f, 0.1f, 0.2f, 0.1f));
        Assert.Equal(-1f, result.LeftStick.Y, Tolerance);
        Assert.Equal(0.875f, result.RightStick.Y, Tolerance);
        Assert.Equal(raw, result with { LeftStick = raw.LeftStick, RightStick = raw.RightStick });
    }

    [Fact]
    public void ExcessiveOuterKeepsOnePointOfTravelAndRespectsDisabledStick()
    {
        Assert.Equal(0.5f, DeadzoneProcessor.ApplyRadial(new(0.805f, 0), 0.8f, 2f).X, Tolerance);
        Assert.Equal(default, DeadzoneProcessor.ApplyRadial(new(1f, 1f), 1f, 1f));
        Assert.Equal(1f, DeadzoneProcessor.ApplyRadial(new(1f, 0), 0.99f, 0.1f).X, Tolerance);
    }

    [Fact]
    public void NormalizationKeepsValidProfilesAndBoundsCorruptInput()
    {
        Assert.Same(DeadzoneSettings.Default, DeadzoneSettings.Default.Normalize());
        var normalized = new DeadzoneSettings(0.8f, 1.2f, 0.9f, 0.8f,
            IdleSeconds: 20, AutoLimit: 0.5f).Normalize();
        Assert.Equal(0.19f, normalized.LeftOuterDeadzone, Tolerance);
        Assert.Equal(0f, normalized.RightOuterDeadzone);
        Assert.Equal(1f, normalized.RightStickDeadzone);
        Assert.Equal(10, normalized.IdleSeconds);
        Assert.Equal(0.3f, normalized.AutoLimit);

        var invalid = new DeadzoneSettings(float.NaN, -1f, float.NaN, -0.1f, IdleSeconds: 0, AutoLimit: 0f);
        Assert.Equal(new(0.08f, 0, 0, 0, false, false, 5, 0.01f), invalid.Normalize());
        Assert.Equal(default, DeadzoneProcessor.ApplyRadial(new(float.NaN, 0f), 0.1f, 0.1f));
    }
}
