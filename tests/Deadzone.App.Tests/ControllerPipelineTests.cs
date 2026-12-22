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
    private readonly DirectoryInfo _directory = Directory.CreateTempSubdirectory("DeadzoneTests-");
    private readonly SettingsService _store;
    private readonly AppSettings _app = new();
    private readonly FakeInput _input = new();
    private readonly FakeOutput _output = new();
    private readonly ControllerPipeline _pipeline;

    public ControllerPipelineTests()
    {
        _store = new SettingsService(_directory.FullName);
        _pipeline = new ControllerPipeline(_input, _output, _store, _app);
        _pipeline.Initialize();
    }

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
    public async Task Switch_StopsOutputAndRestoresIndependentProfiles()
    {
        var first = new DeadzoneSettings(.04f, .05f, .10f, .20f, true, false, 7, .12f);
        var second = new DeadzoneSettings(.06f, .09f, .04f, .02f, false, true, 10, .18f);
        Assert.True((await _pipeline.SwitchControllerAsync("A")).Success);
        _pipeline.SaveDeadzoneForCurrentController(first);
        Assert.True(await _pipeline.EnableOutputAsync());

        var switched = await _pipeline.SwitchControllerAsync("B");
        Assert.True(switched.Success);
        Assert.Equal(DeadzoneSettings.Default, switched.LoadedDeadzone);
        Assert.False(_output.IsStarted);
        Assert.False(_pipeline.IsOutputEnabled);
        _pipeline.SaveDeadzoneForCurrentController(second);
        Assert.Equal(first, (await _pipeline.SwitchControllerAsync("A")).LoadedDeadzone);

        _store.Save(_app);
        var restored = _store.Load();
        Assert.Equal("A", restored.PreferredControllerKey);
        Assert.Equal(first, restored.Controllers["A"].ToSettings());
        Assert.Equal(second, restored.Controllers["B"].ToSettings());
    }

    [Fact]
    public async Task Enable_InitializesOnDemandAndCanRetryWithoutLosingPreview()
    {
        _pipeline.StartMonitoring();
        await WaitForAsync(() => _pipeline.LatestFrame != null);
        Assert.Equal(0, _output.Initializations);

        _output.FailInitialization = true;
        Assert.False(await _pipeline.EnableOutputAsync());
        Assert.False(_pipeline.IsOutputEnabled);
        Assert.Contains("driver unavailable", _pipeline.LastError);
        _pipeline.UpdateSettings(new DeadzoneSettings(.08f, .08f, LeftOuterDeadzone: .10f));
        _input.X = .95f;
        await WaitForAsync(() => _pipeline.LatestFrame?.Processed.LeftStick.X > .999f);

        _output.FailInitialization = false;
        Assert.True(await _pipeline.EnableOutputAsync());
        var submitted = await _output.FirstFrame.Task.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.Equal(1f, submitted.LeftStick.X, 5);
        await _pipeline.DisableOutputAsync();
        Assert.True(await _pipeline.EnableOutputAsync());
        Assert.Equal(2, _output.Initializations);
    }

    [Fact]
    public async Task Unplug_ClearsPreviewAndReconnectsToTheMostRecentlySelectedDevice()
    {
        _app.PreferredControllerKey = "A";
        _pipeline.StartMonitoring();
        await WaitForAsync(() => _pipeline.LatestFrame != null);
        Assert.True((await _pipeline.SwitchControllerAsync("B")).Success);
        var profile = new DeadzoneSettings(.04f, .12f, RightAuto: true);
        _pipeline.UpdateSettings(profile);
        _pipeline.SaveDeadzoneForCurrentController(profile);
        Assert.True(await _pipeline.EnableOutputAsync());
        await _output.FirstFrame.Task.WaitAsync(TimeSpan.FromSeconds(5));

        _input.PluggedIn = false;
        await WaitForAsync(() => !_input.IsOpen);
        Assert.False(_pipeline.IsControllerConnected);
        Assert.False(_output.IsStarted);
        Assert.Null(_pipeline.LatestFrame);

        _input.PluggedIn = true;
        await WaitForAsync(() => _pipeline.LatestFrame != null);
        Assert.Equal("B", _pipeline.CurrentDescriptor?.Key);
        Assert.Equal(profile, _pipeline.CurrentSettings);
        Assert.False(_pipeline.IsOutputEnabled);
    }

    // Synchronize on observable state, independent of the machine's polling frequency.
    private static async Task WaitForAsync(Func<bool> ready,
        [CallerArgumentExpression(nameof(ready))] string? condition = null)
    {
        long deadline = Environment.TickCount64 + 5000;
        while (!ready() && Environment.TickCount64 < deadline)
            await Task.Delay(10);
        Assert.True(ready(), $"Timed out waiting for {condition}");
    }

    private sealed class FakeInput : IControllerInput
    {
        private volatile ControllerDescriptor? _active;
        public volatile bool PluggedIn = true;
        public volatile float X;
        public string ControllerName => _active?.DisplayName ?? "";
        public bool IsInitialized { get; private set; }
        public bool IsOpen => _active != null;
        public bool IsConnected => PluggedIn && IsOpen;
        public ControllerDescriptor? CurrentDescriptor => _active;
        public IReadOnlyList<ControllerDescriptor> AvailableControllers { get; } =
            [new("A", "Alpha", 1, true, true), new("B", "Beta", 2, true, true)];

        public void Initialize() => IsInitialized = true;
        public IReadOnlyList<ControllerDescriptor> EnumerateControllers() => AvailableControllers;
        public bool TryOpen(string? targetKey, out string? errorMessage)
        {
            errorMessage = null;
            if (!PluggedIn) return false;
            _active = AvailableControllers.Single(c => c.Key == (targetKey ?? "A"));
            return true;
        }
        public bool TryRead(out ControllerState state)
        {
            state = new(new(X, 0f), default, 0f, 0f, ControllerButtons.None, DPadDirection.None);
            return IsConnected;
        }
        public void Close() => _active = null;
        public void Dispose() => Close();
    }

    private sealed class FakeOutput : IVirtualController
    {
        public TaskCompletionSource<ControllerState> FirstFrame { get; } =
            new(TaskCreationOptions.RunContinuationsAsynchronously);
        public int Initializations { get; private set; }
        public bool FailInitialization { get; set; }
        public bool IsInitialized { get; private set; }
        public bool IsStarted { get; private set; }
        public string ProfileName => "Test controller";
        public void Initialize()
        {
            Initializations++;
            if (FailInitialization) throw new InvalidOperationException("driver unavailable");
            IsInitialized = true;
        }
        public void Start() => IsStarted = true;
        public void Submit(ControllerState state) => FirstFrame.TrySetResult(state);
        public void Stop() => IsStarted = false;
        public void Dispose() => Stop();
    }
}
