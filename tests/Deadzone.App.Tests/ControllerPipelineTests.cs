using System.Collections.Concurrent;
using System.Runtime.CompilerServices;
using Deadzone.App.Input;
using Deadzone.App.Output;
using Deadzone.App.Services;
using Deadzone.App.Settings;
using Deadzone.Core.Models;
using Xunit;

namespace Deadzone.App.Tests;

public sealed class ControllerPipelineTests : IDisposable
{
    private const string Model = "pad:SeriesX";
    // The IDs, names and keys deliberately exercise common prefixes and identical models.
    private static readonly ControllerDescriptor First = Pad(7, "AB");
    private static readonly ControllerDescriptor Second = Pad(71, "AB1");
    private readonly DirectoryInfo _directory = Directory.CreateTempSubdirectory("DeadzoneTests-");
    private readonly SettingsService _store;
    private readonly AppSettings _app = new();
    private readonly FakeInput _input = new();
    private readonly ConcurrentDictionary<int, FakeOutput> _outputs = new();
    private readonly ControllerPipeline _pipeline;

    public ControllerPipelineTests()
    {
        _store = new SettingsService(_directory.FullName);
        _pipeline = new ControllerPipeline(_input, Output, _store, _app);
    }

    private FakeOutput Output(int slot) => _outputs.GetOrAdd(slot, _ => new FakeOutput());

    public void Dispose()
    {
        _pipeline.Dispose();
        _store.Save(_app); // Flush any pending debounce before removing the isolated file.
        File.Delete(_store.SettingsFilePath);
        _directory.Delete();
    }

    [Fact]
    public void Load_PreservesOldProfilesAndClampsInvalidRanges()
    {
        File.WriteAllText(_store.SettingsFilePath, """
            {"Controllers":{
              "a":{"LeftStickDeadzone":0.05,"RightStickDeadzone":0.12},
              "B":{"LeftStickDeadzone":1.5,"RightStickDeadzone":-0.5,"LeftOuterDeadzone":0.2,
                   "RightOuterDeadzone":0.11,"IdleSeconds":1,"AutoLimit":1.2}
            }}
            """);

        var profiles = _store.Load().Controllers;
        Assert.Equal(new DeadzoneSettings(.05f, .12f), profiles["A"].ToSettings());
        Assert.Equal(new DeadzoneSettings(1f, 0f, 0f, .11f, IdleSeconds: 5, AutoLimit: .30f),
            profiles["B"].ToSettings());
    }

    [Fact]
    public async Task TwoControllers_KeepIndependentSettingsButtonsAndCorrectedOutputs()
    {
        var (a, b) = await StartPairAsync();
        var first = new DeadzoneSettings(.04f, .05f, .10f, .20f, true, false, 7, .12f);
        var second = new DeadzoneSettings(.20f, .09f, .04f, .02f, false, true, 10, .18f);
        Assert.True(_pipeline.UpdateSettings(a, first));
        Assert.True(_pipeline.UpdateSettings(b, second));
        Assert.NotEqual(a.Slot, b.Slot);
        Assert.True(await _pipeline.EnableOutputAsync(a));
        Assert.True(await _pipeline.EnableOutputAsync(b));
        var one = Output(a.Slot);
        var two = Output(b.Slot);

        _input.Set(First, .95f, ControllerButtons.X);
        _input.Set(Second, -.15f, ControllerButtons.Y);
        await WaitForAsync(() => one.Last?.Buttons == ControllerButtons.X && two.Last?.Buttons == ControllerButtons.Y);
        Assert.Equal(1f, one.Last!.Value.LeftStick.X, 5);
        Assert.Equal(0f, two.Last!.Value.LeftStick.X);
        Assert.True(_input.OutputActive);

        await _pipeline.DisableOutputAsync(a);
        Assert.False(one.IsStarted);
        Assert.True(b.IsOutputEnabled);
        Assert.True(_input.OutputActive);
        _input.Set(Second, -1f);
        await WaitForAsync(() => two.Last?.LeftStick.X == -1f);
        await _pipeline.DisableOutputAsync(b);
        await WaitForAsync(() => !_input.OutputActive);

        _store.Save(_app);
        var saved = _store.Load().Controllers;
        Assert.Equal(first, saved[a.ProfileKey].ToSettings());
        Assert.Equal(second, saved[b.ProfileKey].ToSettings());
    }

    [Fact]
    public async Task AutoCalibration_MovementOnOnePadDoesNotBlockTheOther()
    {
        var (a, b) = await StartPairAsync();
        var profile = new DeadzoneSettings(.03f, .04f, LeftAuto: true);
        Assert.True(_pipeline.UpdateSettings(a, profile));
        Assert.True(_pipeline.UpdateSettings(b, profile));

        _input.Set(First, 0, ControllerButtons.A);
        _input.Set(Second, .07f);
        await WaitForAsync(() => a.LatestFrame?.Raw.Buttons == ControllerButtons.A &&
                                 b.LatestFrame?.Calibration.QuietMilliseconds > 200);
        Assert.Equal(0, a.LatestFrame!.Value.Calibration.QuietMilliseconds);

        _input.Set(First, .08f);
        _input.Set(Second, -.75f);
        await WaitForAsync(() => b.LatestFrame?.Raw.LeftStick.X == -.75f &&
                                 a.LatestFrame?.Calibration.QuietMilliseconds > 200);
        Assert.Equal(0, b.LatestFrame!.Value.Calibration.QuietMilliseconds);
    }

    [Fact]
    public async Task AutoCalibration_OnlyTheRestingPadLearnsAfterTheFullIdleWindow()
    {
        var (playing, resting) = await StartPairAsync();
        var profile = new DeadzoneSettings(.03f, .04f, LeftAuto: true, IdleSeconds: 5);
        Assert.True(_pipeline.UpdateSettings(playing, profile));
        Assert.True(_pipeline.UpdateSettings(resting, profile));
        Assert.True(await _pipeline.EnableOutputAsync(playing));
        Assert.True(await _pipeline.EnableOutputAsync(resting));
        var one = Output(playing.Slot);
        var two = Output(resting.Slot);

        // The same offset on both sticks initially gets through the manual minimum.
        _input.Set(First, .08f, ControllerButtons.A);
        _input.Set(Second, .08f);
        await WaitForAsync(() => one.Last?.Buttons == ControllerButtons.A &&
                                 one.Last?.LeftStick.X > 0 && two.Last?.LeftStick.X > 0);
        await WaitForAsync(() => resting.LatestFrame?.Calibration.IsCalibrating == true &&
                                 two.Last?.LeftStick.X == 0, timeoutMs: 15000);

        var learned = resting.LatestFrame!.Value.Calibration;
        Assert.Equal(5000, learned.QuietMilliseconds);
        Assert.Equal(.09f, learned.LeftInner, 5);
        Assert.Equal(profile, resting.CurrentSettings); // Learning must not overwrite the manual minimum.
        // Confirm that the playing pad continued to poll and submit after the other learned.
        _input.Set(First, .08f, ControllerButtons.A | ControllerButtons.Y);
        await WaitForAsync(() => one.Last?.Buttons == (ControllerButtons.A | ControllerButtons.Y));
        var active = playing.LatestFrame!.Value;
        Assert.Equal(ControllerButtons.A | ControllerButtons.Y, active.Raw.Buttons);
        Assert.Equal(0, active.Calibration.QuietMilliseconds);
        Assert.False(active.Calibration.IsCalibrating);
        Assert.Equal(profile.LeftStickDeadzone, active.Calibration.LeftInner);
        Assert.True(one.Last!.Value.LeftStick.X > 0);
    }

    [Fact]
    public async Task Enable_InitializesOnDemandAndRetriesWithoutDisruptingOtherOutput()
    {
        var (a, b) = await StartPairAsync();
        Assert.All(_outputs.Values, output => Assert.Equal(0, output.Initializations));
        Assert.True(await _pipeline.EnableOutputAsync(a));
        var other = Output(b.Slot);
        other.FailInitialization = true;
        Assert.False(await _pipeline.EnableOutputAsync(b));
        Assert.False(b.IsOutputEnabled);
        Assert.Contains("driver unavailable", b.LastError);
        Assert.True(a.IsOutputEnabled);
        Assert.True(_input.OutputActive);
        _input.Set(First, 1f);
        _input.Set(Second, -.7f);
        await WaitForAsync(() => Output(a.Slot).Last?.LeftStick.X == 1f &&
                                 b.LatestFrame?.Raw.LeftStick.X == -.7f);

        other.FailInitialization = false;
        Assert.True(await _pipeline.EnableOutputAsync(b));
        await WaitForAsync(() => other.Last?.LeftStick.X < -.6f);
        Assert.Equal(2, other.Initializations);
        Assert.Equal(1, Output(a.Slot).Initializations);
    }

    [Fact]
    public async Task SubmissionFailure_StopsOnlyTheAffectedOutput()
    {
        var (a, b) = await StartPairAsync();
        Assert.True(await _pipeline.EnableOutputAsync(a));
        Assert.True(await _pipeline.EnableOutputAsync(b));
        var failed = Output(a.Slot);
        failed.FailSubmit = true;
        _input.Set(First, .6f);
        await WaitForAsync(() => !a.IsOutputEnabled && !failed.IsStarted && a.LastError != null);

        _input.Set(First, -.15f);
        _input.Set(Second, 1f, ControllerButtons.Y);
        await WaitForAsync(() => a.LatestFrame?.Raw.LeftStick.X == -.15f &&
                                 Output(b.Slot).Last?.Buttons == ControllerButtons.Y);
        Assert.True(b.IsOutputEnabled);
        Assert.True(_input.OutputActive);
    }

    [Fact]
    public async Task Unplug_PreservesOtherControllerAndReconnectsUsingExactPersistentKey()
    {
        var (a, b) = await StartPairAsync();
        var profile = new DeadzoneSettings(.04f, .12f, RightAuto: true);
        Assert.True(_pipeline.UpdateSettings(a, profile));
        Assert.True(await _pipeline.EnableOutputAsync(a));
        Assert.True(await _pipeline.EnableOutputAsync(b));
        var one = Output(a.Slot);
        var two = Output(b.Slot);
        _input.Remove(First);
        _pipeline.RefreshAvailableControllers();
        await WaitForAsync(() => !a.IsConnected && !one.IsStarted);
        Assert.False(a.IsOutputEnabled);
        Assert.Null(a.LatestFrame);
        Assert.False(_pipeline.UpdateSettings(a, DeadzoneSettings.Default));
        Assert.False(await _pipeline.EnableOutputAsync(a));
        Assert.True(b.IsOutputEnabled);
        Assert.True(_input.OutputActive);
        _input.Set(Second, -.95f, ControllerButtons.B);
        await WaitForAsync(() => two.Last?.Buttons == ControllerButtons.B);

        var replugged = First with { InstanceId = 111 };
        _input.Set(replugged, .2f);
        _pipeline.RefreshAvailableControllers();
        await WaitForAsync(() => Live(replugged)?.LatestFrame != null);
        var restored = Live(replugged)!;
        Assert.Equal(a.ProfileKey, restored.ProfileKey);
        Assert.Equal(profile, restored.CurrentSettings);
        Assert.False(restored.IsOutputEnabled);
        Assert.Equal(Second.InstanceId, b.Descriptor!.InstanceId);
        Assert.Equal(DeadzoneSettings.Default, b.CurrentSettings);
        Assert.True(b.IsOutputEnabled);
    }

    [Fact]
    public async Task PrefixAlone_CannotInheritAnotherControllersProfile()
    {
        var saved = new DeadzoneSettings(.18f, .22f);
        _app.Controllers[First.Key] = ControllerDeadzoneSettings.FromSettings(First.DisplayName, saved);
        _app.PreferredControllerKey = First.Key;
        _input.Set(Second);
        Start();
        await WaitForAsync(() => Live(Second)?.LatestFrame != null);
        Assert.NotEqual(First.Key, Live(Second)!.ProfileKey);
        Assert.Equal(DeadzoneSettings.Default, Live(Second)!.CurrentSettings);
        Assert.Equal(saved, _app.Controllers[First.Key].ToSettings());
    }

    [Fact]
    public async Task LoneAnonymousPad_RequiresConfirmationBeforeRestoringItsProfileOnANewConnection()
    {
        var original = Pad(7);
        _input.Set(original);
        Start();
        await WaitForAsync(() => Live(original)?.LatestFrame != null);
        var first = Live(original)!;
        var tuning = new DeadzoneSettings(.12f, .06f, .15f, .03f, RightAuto: true);
        Assert.True(_pipeline.UpdateSettings(first, tuning));
        Assert.True(await _pipeline.EnableOutputAsync(first));

        _input.Remove(original);
        _pipeline.RefreshAvailableControllers();
        await WaitForAsync(() => _pipeline.Sessions.Count == 0 && !Output(first.Slot).IsStarted);
        // The next instance might be an identical pad that was never present alongside the first.
        var returning = Pad(107);
        _input.Set(returning);
        _pipeline.RefreshAvailableControllers();
        await WaitForAsync(() => _pipeline.Sessions.Count > 0);
        Assert.Null(Live(returning));
        var pending = Assert.Single(_pipeline.Sessions, s => s.ProfileKey == first.ProfileKey);
        Assert.True(pending.NeedsConfirmation);
        Assert.False(await _pipeline.EnableOutputAsync(pending));
        Assert.True(_pipeline.BeginIdentification(pending));
        await _input.ObserveAsync();
        _input.Set(returning, buttons: ControllerButtons.A);
        await WaitForAsync(() => Live(returning)?.ProfileKey == first.ProfileKey);
        var confirmed = Live(returning)!;
        Assert.Equal(tuning, confirmed.CurrentSettings);
        Assert.Equal(first.Slot, confirmed.Slot);
        Assert.False(confirmed.IsOutputEnabled);
    }

    [Fact]
    public async Task DuplicateSerial_RemainsAmbiguousAfterRestartWithOnlyOnePad()
    {
        var duplicate = Pad(14, "DUPLICATE") with { IsReliableIdentity = false };
        _input.Set(duplicate);
        _input.Set(duplicate with { InstanceId = 15 });
        Start();
        await WaitForAsync(() => _pipeline.Sessions.Count(s => s.NeedsConfirmation) == 2);
        var profiles = _pipeline.Sessions.Select(s => s.ProfileKey).Order().ToArray();
        _pipeline.Dispose();
        _store.Save(_app);

        // A new SDL session sees just one serial and has no in-memory collision history.
        var input = new FakeInput();
        input.Set(duplicate with { InstanceId = 93, IsReliableIdentity = true });
        using var restarted = new ControllerPipeline(input, _ => new FakeOutput(), _store, _store.Load());
        restarted.StartMonitoring();
        await WaitForAsync(() => restarted.Sessions.Count > 0);
        Assert.All(restarted.Sessions, session => Assert.True(session.NeedsConfirmation));
        Assert.Equal(profiles, restarted.Sessions.Select(s => s.ProfileKey).Order().ToArray());
    }

    [Fact]
    public async Task SimultaneousPress_RequiresBothPadsToReleaseBeforeOneCanClaimAProfile()
    {
        var left = Pad(4);
        var right = Pad(5);
        _input.Set(left);
        _input.Set(right);
        Start();
        await WaitForAsync(() => _pipeline.Sessions.Count(s => s.NeedsConfirmation) == 2);
        var choice = _pipeline.Sessions[0];
        Assert.True(_pipeline.BeginIdentification(choice));
        await _input.ObserveAsync();
        _input.PressTogether(left, right);
        await _input.ObserveAsync();
        Assert.Equal(2, _pipeline.Sessions.Count(s => s.NeedsConfirmation));
        _input.Set(left);
        await _input.ObserveAsync();
        Assert.Null(Live(right)); // Continuing to hold A is not a new press.
        Assert.Same(choice, _pipeline.Identifying);
        _input.Set(right);
        await _input.ObserveAsync();
        _input.Set(right, buttons: ControllerButtons.A);
        await WaitForAsync(() => Live(right)?.ProfileKey == choice.ProfileKey);
        Assert.Null(Live(left));
    }

    [Fact]
    public async Task IdentificationReadFailure_LeavesAnAssignedControllerRunning()
    {
        var candidate = Pad(10);
        _input.Set(First);
        _input.Set(candidate);
        _input.Set(Pad(11));
        Start();
        await WaitForAsync(() => Live(First)?.LatestFrame != null &&
                                 _pipeline.Sessions.Count(s => s.NeedsConfirmation) == 2);
        var active = Live(First)!;
        Assert.True(await _pipeline.EnableOutputAsync(active));
        var output = Output(active.Slot);
        await WaitForAsync(() => output.Last != null);
        _input.FailOnNextRead = candidate;
        Assert.True(_pipeline.BeginIdentification(_pipeline.Sessions.First(s => s.NeedsConfirmation)));
        await WaitForAsync(() => _input.FailOnNextRead == null);

        _input.Set(First, .94f, ControllerButtons.Y);
        await WaitForAsync(() => output.Last?.Buttons == ControllerButtons.Y);
        Assert.Same(active, Live(First));
        Assert.True(active.IsOutputEnabled);
        Assert.True(output.IsStarted);
        Assert.True(_input.OutputActive);
        Assert.Null(Live(candidate));
    }

    [Fact]
    public async Task IdenticalPads_RequireNewPressFromAnUnassignedDeviceAndNeverGuessOnReconnect()
    {
        var left = Pad(7);
        var right = Pad(71);
        _input.Set(left);
        _input.Set(right, buttons: ControllerButtons.A);
        Start();
        await WaitForAsync(() => _pipeline.Sessions.Count(s => s.NeedsConfirmation) == 2);
        var pending = _pipeline.Sessions.Where(s => s.NeedsConfirmation).OrderBy(s => s.Slot).ToArray();
        Assert.NotEqual(pending[0].ProfileKey, pending[1].ProfileKey);
        Assert.False(await _pipeline.EnableOutputAsync(pending[0]));

        Assert.True(_pipeline.BeginIdentification(pending[0]));
        await _input.ObserveAsync();
        Assert.True(pending[0].NeedsConfirmation); // The right pad was already holding A.
        Assert.Null(Live(right));
        _input.Set(right);
        await _input.ObserveAsync();
        _input.Set(right, buttons: ControllerButtons.A);
        await WaitForAsync(() => Live(right)?.ProfileKey == pending[0].ProfileKey);
        var first = Live(right)!;
        _input.Set(right);
        var settings = new DeadzoneSettings(.13f, .02f);
        Assert.True(_pipeline.UpdateSettings(first, settings));
        Assert.True(await _pipeline.EnableOutputAsync(first));

        var remaining = Assert.Single(_pipeline.Sessions, s => s.NeedsConfirmation);
        Assert.True(_pipeline.BeginIdentification(remaining));
        await _input.ObserveAsync();
        _input.Set(right, buttons: ControllerButtons.A);
        _input.Set(left, buttons: ControllerButtons.B);
        await WaitForAsync(() => Output(first.Slot).Last?.Buttons == ControllerButtons.A);
        await _input.ObserveAsync();
        Assert.True(remaining.NeedsConfirmation); // An assigned pad cannot claim another profile.
        Assert.Null(Live(left));
        _input.Set(left, buttons: ControllerButtons.A);
        await WaitForAsync(() => Live(left)?.ProfileKey == remaining.ProfileKey);
        var second = Live(left)!;
        Assert.True(await _pipeline.EnableOutputAsync(second));

        _input.Remove(right);
        _pipeline.RefreshAvailableControllers();
        await WaitForAsync(() => !first.IsConnected && !first.IsOutputEnabled);
        Assert.True(second.IsOutputEnabled);
        Assert.Equal(left.InstanceId, second.Descriptor!.InstanceId);

        var replugged = Pad(107);
        _input.Set(replugged);
        _pipeline.RefreshAvailableControllers();
        await WaitForAsync(() => _pipeline.Sessions.Any(s => s.NeedsConfirmation && s.ProfileKey == first.ProfileKey));
        Assert.Null(Live(replugged));
        var returning = _pipeline.Sessions.Single(s => s.ProfileKey == first.ProfileKey);
        Assert.True(_pipeline.BeginIdentification(returning));
        await _input.ObserveAsync();
        _input.Set(replugged, buttons: ControllerButtons.A);
        await WaitForAsync(() => Live(replugged)?.ProfileKey == first.ProfileKey);
        Assert.Equal(settings, Live(replugged)!.CurrentSettings);
        Assert.False(Live(replugged)!.IsOutputEnabled);
        Assert.True(second.IsOutputEnabled);
    }

    [Fact]
    public async Task CancelIdentification_DoesNotConsumeALaterButtonPress()
    {
        var pad = Pad(4);
        _input.Set(pad);
        _input.Set(Pad(5));
        Start();
        await WaitForAsync(() => _pipeline.Sessions.Count(s => s.NeedsConfirmation) == 2);
        Assert.True(_pipeline.BeginIdentification(_pipeline.Sessions.First(s => s.NeedsConfirmation)));
        await _input.ObserveAsync();
        _pipeline.CancelIdentification();
        _input.Set(pad, buttons: ControllerButtons.A);
        await _input.ObserveAsync();
        Assert.Null(Live(pad));
        Assert.Equal(2, _pipeline.Sessions.Count(s => s.NeedsConfirmation));
    }

    private void Start()
    {
        _pipeline.StartMonitoring();
    }

    private async Task<(ControllerSession, ControllerSession)> StartPairAsync()
    {
        _input.Set(First);
        _input.Set(Second);
        Start();
        await WaitForAsync(() => Live(First)?.LatestFrame != null && Live(Second)?.LatestFrame != null);
        return (Live(First)!, Live(Second)!);
    }

    private ControllerSession? Live(ControllerDescriptor pad) =>
        _pipeline.Sessions.SingleOrDefault(s => s.IsConnected && s.Descriptor?.InstanceId == pad.InstanceId);

    private static ControllerDescriptor Pad(uint id, string? serial = null) =>
        new(serial == null ? Model : $"{Model}#serial:{serial}", "Xbox Series Controller",
            id, serial != null, true, ModelKey: Model);

    private static async Task WaitForAsync(Func<bool> ready, int timeoutMs = 5000,
        [CallerArgumentExpression(nameof(ready))] string? condition = null)
    {
        long deadline = Environment.TickCount64 + timeoutMs;
        while (!ready() && Environment.TickCount64 < deadline)
            await Task.Delay(10);
        Assert.True(ready(), $"Timed out waiting for {condition}");
    }

    private sealed class FakeInput : IControllerInput
    {
        private readonly ConcurrentDictionary<uint, (ControllerDescriptor Pad, ControllerState State)> _pads = new();
        private int _ticks;
        private Action? _nextUpdate;
        public volatile bool OutputActive;
        public volatile ControllerDescriptor? FailOnNextRead;

        public void Set(ControllerDescriptor pad, float x = 0, ControllerButtons buttons = ControllerButtons.None) =>
            _pads[pad.InstanceId] = (pad, new ControllerState(new(x, 0), default, 0, 0, buttons, DPadDirection.None));

        public void Remove(ControllerDescriptor pad) => _pads.TryRemove(pad.InstanceId, out _);
        public void Initialize() { }
        public void SetOutputActive(bool active) => OutputActive = active;
        public IReadOnlyList<ControllerDescriptor> EnumerateControllers() =>
            _pads.Values.Select(p => p.Pad).OrderBy(p => p.InstanceId).ToArray();

        // Apply both button changes on the input thread before either pad is read.
        public void PressTogether(ControllerDescriptor left, ControllerDescriptor right) =>
            Interlocked.Exchange(ref _nextUpdate, () =>
            {
                Set(left, buttons: ControllerButtons.A);
                Set(right, buttons: ControllerButtons.A);
            });

        public void Update()
        {
            Interlocked.Exchange(ref _nextUpdate, null)?.Invoke();
            Interlocked.Increment(ref _ticks);
        }

        public async Task ObserveAsync()
        {
            int start = Volatile.Read(ref _ticks);
            await Task.Delay(110);
            await WaitForAsync(() => Volatile.Read(ref _ticks) >= start + 2);
        }

        public bool TryRead(uint instanceId, out ControllerState state)
        {
            if (FailOnNextRead?.InstanceId == instanceId)
            {
                FailOnNextRead = null;
                throw new InvalidOperationException("simulated read failure");
            }
            bool present = _pads.TryGetValue(instanceId, out var item);
            state = item.State;
            return present;
        }

        public void Dispose() => _pads.Clear();
    }

    private sealed class FakeOutput : IVirtualController
    {
        private sealed record Submission(ControllerState State);
        private volatile Submission? _last;
        private volatile bool _started;
        public volatile bool FailInitialization;
        public volatile bool FailSubmit;
        public int Initializations { get; private set; }
        public ControllerState? Last => _last?.State;
        public bool IsStarted => _started;
        public bool IsInitialized { get; private set; }
        public string ProfileName => "Test controller";
        public void Initialize()
        {
            Initializations++;
            if (FailInitialization) throw new InvalidOperationException("driver unavailable");
            IsInitialized = true;
        }
        public void Start() => _started = true;
        public void Submit(ControllerState state)
        {
            if (FailSubmit) throw new InvalidOperationException("output lost");
            _last = new(state);
        }
        public void Stop() => _started = false;
        public void Dispose() => Stop();
    }
}
