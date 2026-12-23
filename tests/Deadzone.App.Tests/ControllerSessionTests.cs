using Deadzone.App.Input;
using Deadzone.App.Output;
using Deadzone.App.Services;
using Deadzone.Core.Models;
using Deadzone.Core.Processing;
using Xunit;

namespace Deadzone.App.Tests;

public sealed class ControllerSessionTests
{
    [Fact]
    public void UnchangedOutput_UsesIndependentHundredMillisecondHeartbeats()
    {
        var a = new FakeOutput();
        var b = new FakeOutput();
        var first = Create(a, slot: 0);
        var second = Create(b, slot: 1);
        first.Process(default, 0);
        second.Process(default, 40);
        first.Process(default, 99);
        second.Process(default, 99);
        Assert.Equal(1, a.Reports);
        Assert.Equal(1, b.Reports);

        first.Process(default, 100);
        second.Process(default, 100);
        Assert.Equal(2, a.Reports);
        Assert.Equal(1, b.Reports);

        var pressed = default(ControllerState) with { Buttons = ControllerButtons.X };
        first.Process(pressed, 120);
        second.Process(default, 140);
        first.Process(pressed, 219);
        Assert.Equal(3, a.Reports);
        Assert.Equal(2, b.Reports);
        first.Process(pressed, 220);
        Assert.Equal(4, a.Reports);
        Assert.Equal(pressed, a.Last);
        Assert.Equal(default(ControllerState), b.Last);
    }

    [Fact]
    public void ChangedControls_AreSubmittedImmediatelyIncludingOneAxisStepAndRelease()
    {
        const float step = 1f / short.MaxValue;
        var output = new FakeOutput();
        var session = Create(output, new(0, 0));
        ControllerState neutral = default;
        ControllerState[] inputs =
        [
            neutral,
            neutral with { Buttons = ControllerButtons.A },
            neutral with { Buttons = ControllerButtons.A | ControllerButtons.RightBumper },
            neutral,
            neutral with { DPad = DPadDirection.NorthEast },
            neutral with { DPad = DPadDirection.North },
            neutral,
            neutral with { LeftTrigger = step },
            neutral,
            neutral with { RightTrigger = step },
            neutral,
            neutral with { LeftStick = new(step, 0) },
            neutral with { LeftStick = new(step, -step) },
            neutral,
            neutral with { RightStick = new(-step, 0) },
            neutral with { RightStick = new(-step, step) },
            neutral
        ];

        for (int i = 0; i < inputs.Length; i++)
        {
            session.Process(inputs[i], i * 4);
            Assert.Equal(i + 1, output.Reports);
            Assert.Equal(inputs[i], output.Last);
            var frame = Snapshot(session);
            Assert.Equal(inputs[i], frame.Raw);
            Assert.Equal(inputs[i], frame.Processed);
        }
    }

    [Fact]
    public void MovementInsideDeadzone_UpdatesRawPreviewWithoutSendingDuplicateNeutralReports()
    {
        var output = new FakeOutput();
        var session = Create(output);
        var drift = default(ControllerState) with { LeftStick = new(.05f, -.01f) };
        session.Process(default, 1000);
        var original = Snapshot(session);
        session.Process(drift, 1004);
        var latest = Snapshot(session);
        Assert.Equal(default(ControllerState), original.Raw);
        Assert.Equal(drift, latest.Raw);
        Assert.Equal(default(ControllerState), latest.Processed);
        Assert.Equal(1, output.Reports);
    }

    [Fact]
    public void ProfileChange_ReprocessesStationarySticksBeforeNextHeartbeat()
    {
        var output = new FakeOutput();
        var session = Create(output, new(0, 0));
        var raw = default(ControllerState) with { LeftStick = new(.12f, 0), RightStick = new(0, -.90f) };
        session.Process(raw, 1000);
        Assert.Equal(raw, output.Last);

        session.Configure(new(.15f, 0, RightOuterDeadzone: .20f));
        session.Process(raw, 1004);
        var frame = Snapshot(session);
        Assert.Equal(raw, frame.Raw);
        Assert.Equal(new CalibrationResult(.15f, 0, 0, false), frame.Calibration);
        Assert.Equal(default(StickVector), frame.Processed.LeftStick);
        Assert.Equal(-1f, frame.Processed.RightStick.Y, 5);
        Assert.Equal(2, output.Reports);
        Assert.Equal(frame.Processed, output.Last);
    }

    [Fact]
    public void CalibrationThreshold_UpdatesStationaryOutputBetweenHeartbeats()
    {
        var output = new FakeOutput();
        var session = Create(output, new(.03f, .04f, LeftAuto: true, IdleSeconds: 5));
        var raw = default(ControllerState) with { LeftStick = new(.08f, 0) };
        // The final heartbeat is at 4932 ms. The correction must arrive at 5000 ms.
        for (int ms = 0; ms <= 4932; ms += 137)
            session.Process(raw, ms);
        int reports = output.Reports;
        session.Process(raw, 4999);
        var before = Snapshot(session);
        Assert.Equal(new CalibrationResult(.03f, .04f, 4999, false), before.Calibration);
        Assert.True(output.Last.LeftStick.X > 0);
        Assert.Equal(reports, output.Reports);

        session.Process(raw, 5000);
        var after = Snapshot(session);
        Assert.Equal(raw, after.Raw);
        Assert.Equal(new CalibrationResult(.09f, .04f, 5000, true), after.Calibration);
        Assert.Equal(default(ControllerState), after.Processed);
        Assert.Equal(reports + 1, output.Reports);
        Assert.Equal(after.Processed, output.Last);
        Assert.True(before.Processed.LeftStick.X > 0);
    }

    [Fact]
    public void MixedInputsAndRetuning_MatchTheUncachedProcessorAtEverySample()
    {
        var output = new FakeOutput();
        var settings = new DeadzoneSettings(.03f, .05f, .12f, .20f, true, true, 5);
        var session = Create(output, settings);
        var reference = new IdleCalibration();
        var random = new Random(412);
        StickVector Next() => new(random.Next(-32768, 32768) / 32768f, random.Next(-32768, 32768) / 32768f);

        for (int i = 0; i < 8000; i++)
        {
            // Hold both sticks near center through a complete learning cycle,
            // then mix axes, releases, and profile changes during active play.
            var raw = i < 2000
                ? new ControllerState(new(.084f, 0), new(.01f, .061f), 0, 0, 0, 0)
                : new ControllerState(Next(), Next(), random.NextSingle(), 0,
                    i % 3 == 0 ? ControllerButtons.B : ControllerButtons.None, DPadDirection.None);
            if (i >= 2000 && i % 131 == 0)
            {
                settings = new DeadzoneSettings(random.NextSingle(), random.NextSingle(),
                    random.NextSingle(), random.NextSingle()).Normalize();
                session.Configure(settings);
            }

            var calibration = reference.Update(raw, settings, i * 4);
            var expected = DeadzoneProcessor.Apply(raw, settings, calibration);
            session.Process(raw, i * 4);
            var frame = Snapshot(session);
            Assert.Equal(calibration, frame.Calibration);
            Assert.Equal(expected, frame.Processed);
            Assert.Equal(expected, output.Last);
        }
    }

    [Fact]
    public void Reenable_SendsFirstReportEvenWhenItMatchesThePreviousOutput()
    {
        var output = new FakeOutput();
        var session = Create(output);
        var held = default(ControllerState) with { Buttons = ControllerButtons.LeftBumper };
        session.Process(held, 10);
        session.Disable();
        session.Process(default, 14);
        Assert.Equal(default(ControllerState), Snapshot(session).Raw);
        session.Process(held, 18);
        Assert.Equal(1, output.Reports);
        session.Enable();
        session.Process(held, 22);
        Assert.Equal(2, output.Reports);
        Assert.Equal(held, output.Last);
    }

    [Fact]
    public void Retire_ReleasesHeldControlsImmediatelyAndClearsPreview()
    {
        var output = new FakeOutput();
        var session = Create(output);
        session.Process(new(new(.8f, 0), default, .75f, 0, ControllerButtons.Y, DPadDirection.South), 10);
        session.Retire();
        Assert.Equal(2, output.Reports);
        Assert.Equal(default(ControllerState), output.Last);
        Assert.False(session.IsConnected);
        Assert.False(session.IsOutputEnabled);
        Assert.Null(session.LatestFrame);
    }

    [Fact]
    public void FailedHeartbeat_ReachesPipelineAndFailedNeutralDoesNotPreventRetirement()
    {
        var output = new FakeOutput();
        var session = Create(output);
        var held = default(ControllerState) with { RightTrigger = 1 };
        session.Process(held, 10);
        output.Fail = true;
        session.Process(held, 109);
        Assert.Throws<InvalidOperationException>(() => session.Process(held, 110));
        session.Retire();
        Assert.False(session.IsConnected);
        Assert.False(session.IsOutputEnabled);
        Assert.Null(session.LatestFrame);
    }

    [Fact]
    public async Task ConcurrentPreview_AlwaysCopiesOneCompleteSample()
    {
        var session = Create(new FakeOutput(), new(0, 0));
        var first = new ControllerState(new(-1, .2f), new(.3f, 1), .4f, .2f, ControllerButtons.X, DPadDirection.West);
        var second = new ControllerState(new(.8f, -.6f), new(-.2f, .7f), 1, 0, ControllerButtons.A, DPadDirection.North);
        session.Process(first, 0);
        var initial = Snapshot(session);
        using var stop = new CancellationTokenSource();
        var writer = Task.Factory.StartNew(() =>
        {
            for (int i = 1; !stop.IsCancellationRequested; i++)
                session.Process((i & 1) == 0 ? first : second, i);
        }, CancellationToken.None, TaskCreationOptions.LongRunning, TaskScheduler.Default);

        try
        {
            Assert.True(SpinWait.SpinUntil(() => session.APressed, TimeSpan.FromSeconds(3)));
            for (int i = 0; i < 20000; i++)
            {
                var frame = Snapshot(session);
                Assert.True(frame.Raw == first || frame.Raw == second);
                Assert.Equal(frame.Raw, frame.Processed);
            }
            Assert.Equal(first, initial.Raw);
            Assert.Equal(first, initial.Processed);
        }
        finally
        {
            stop.Cancel();
            await writer;
        }
    }

    [Fact]
    public void SteadyStateProcessing_DoesNotAllocatePerPollForMovementOrIdleCountdown()
    {
        var output = new FakeOutput();
        var moving = Create(output, slot: 0);
        var resting = Create(new FakeOutput(), new(.03f, .04f, LeftAuto: true, IdleSeconds: 10), slot: 1);
        var raw = default(ControllerState) with { LeftStick = new(.08f, 0) };
        void Poll(int ms)
        {
            moving.Process(raw with { LeftStick = new((ms & 1) == 0 ? -.5f : .6f, 0) }, ms);
            resting.Process(raw, ms);
        }

        for (int ms = 0; ms < 4096; ms++) Poll(ms);
        long start = GC.GetAllocatedBytesForCurrentThread();
        for (int ms = 4096; ms < 8192; ms++) Poll(ms);
        long bytes = GC.GetAllocatedBytesForCurrentThread() - start;

        Assert.Equal(8192, output.Reports);
        Assert.Equal(8191, Snapshot(resting).Calibration.QuietMilliseconds);
        // Allow a small fixed overhead, but even one object per poll will exceed this budget.
        Assert.True(bytes <= 1024, $"Allocated {bytes} bytes for 8192 warmed-up session polls.");
    }

    private static FrameSnapshot Snapshot(ControllerSession session) =>
        session.LatestFrame ?? throw new InvalidOperationException("Expected a published controller frame.");

    private static ControllerSession Create(FakeOutput output, DeadzoneSettings? settings = null, int slot = 0)
    {
        var pad = new ControllerDescriptor($"pad:{slot}", "Test pad", (uint)slot + 1, true, true);
        var session = new ControllerSession(pad.Key, "test", slot, pad.DisplayName,
            settings ?? DeadzoneSettings.Default, pad) { Output = output };
        session.Enable();
        return session;
    }

    private sealed class FakeOutput : IVirtualController
    {
        public bool IsInitialized => true;
        public bool IsStarted => true;
        public string ProfileName => "Test pad";
        public int Reports { get; private set; }
        public ControllerState Last { get; private set; }
        public bool Fail { get; set; }
        public void Initialize() { }
        public void Start() { }
        public void Stop() { }
        public void Dispose() { }
        public void Submit(ControllerState state)
        {
            if (Fail) throw new InvalidOperationException("Simulated output failure.");
            Reports++;
            Last = state;
        }
    }
}
