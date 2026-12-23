using Deadzone.App.Input;
using Deadzone.App.Output;
using Deadzone.Core.Models;
using Deadzone.Core.Processing;

namespace Deadzone.App.Services;

/// <summary>One live connection or one unclaimed profile. Never reuse a connection after unplug.</summary>
public sealed class ControllerSession
{
    private readonly IdleCalibration _calibration = new();
    private volatile DeadzoneSettings _settings;
    // Only the input thread publishes or retires frames. Write the inactive
    // buffer first, then publish its sequence. The UI never blocks sampling.
    private readonly FrameSnapshot[] _frames = new FrameSnapshot[2];
    private long _published;
    private volatile bool _aPressed;
    private DeadzoneSettings? _processedSettings;
    private RadialDeadzone _left, _right;
    private const int HeartbeatMs = 100;
    private ControllerState _lastReport;
    private long _lastReportMs;
    private volatile int _outputGeneration;
    private int _reportedGeneration;
    private volatile bool _retired;
    private volatile bool _enabled;
    private volatile string? _error;

    internal ControllerSession(string key, string model, int slot, string name, DeadzoneSettings settings,
        ControllerDescriptor? descriptor)
    {
        ProfileKey = key;
        Model = model;
        Slot = slot;
        Name = name;
        Label = $"Pad {slot + 1}  ·  {name}";
        Descriptor = descriptor;
        _settings = settings;
    }

    public string ProfileKey { get; }
    internal string Model { get; }
    internal string Name { get; }
    public string Label { get; }
    public int Slot { get; }
    public ControllerDescriptor? Descriptor { get; }
    public bool NeedsConfirmation => Descriptor == null && !_retired;
    public bool IsConnected => Descriptor != null && !_retired;
    public bool IsOutputEnabled => _enabled && IsConnected;
    public DeadzoneSettings CurrentSettings => _settings;
    public FrameSnapshot? LatestFrame
    {
        get
        {
            while (true)
            {
                long sequence = Volatile.Read(ref _published);
                if (sequence == 0) return null;
                var frame = _frames[sequence & 1];
                // A preempted reader may have missed two or more publications.
                // Complete the copy before checking for a reused buffer.
                Thread.MemoryBarrier();
                if (Volatile.Read(ref _published) == sequence) return frame;
            }
        }
    }

    internal bool APressed => _aPressed;
    public string? LastError => _error;

    // Only lifecycle operations create or dispose an output. The input loop reads it
    // after Enabled becomes true, without waiting for other pads to initialize.
    internal IVirtualController? Output;
    internal bool Guarded;
    internal void Configure(DeadzoneSettings settings) => _settings = settings;
    internal void Fail(string message) => _error = message;
    internal void Enable()
    {
        _error = null;
        // The first sample of every newly started output must be sent even
        // when a quick stop/start took place entirely between input ticks.
        ++_outputGeneration;
        _enabled = true;
    }
    internal void Disable() => _enabled = false;
    internal void Retire()
    {
        // Release held controls even if another pad is in slow driver setup.
        if (_enabled)
        {
            try { Output?.Submit(default); }
            catch { /* Stop still attempts a final neutral report during teardown. */ }
        }
        _enabled = false;
        _aPressed = false;
        Interlocked.Exchange(ref _published, 0);
        _retired = true;
    }

    internal void Process(ControllerState raw, long now)
    {
        var settings = _settings;
        var calibration = _calibration.Update(raw, settings, now);
        // Calibration still sees every sample, including quiet, stationary
        // input. A change to the countdown alone doesn't affect the stick math.
        long sequence = _published;
        ref readonly var previous = ref _frames[sequence & 1];
        bool tuningChanged = !ReferenceEquals(_processedSettings, settings) ||
            previous.Calibration.LeftInner != calibration.LeftInner ||
            previous.Calibration.RightInner != calibration.RightInner;
        if (tuningChanged)
        {
            _processedSettings = settings;
            _left = new(calibration.LeftInner, settings.LeftOuterDeadzone);
            _right = new(calibration.RightInner, settings.RightOuterDeadzone);
        }

        bool unchanged = !tuningChanged && previous.Raw == raw;
        var processed = unchanged ? previous.Processed : raw with
        {
            LeftStick = _left.Apply(raw.LeftStick),
            RightStick = _right.Apply(raw.RightStick)
        };
        if (!unchanged || previous.Calibration != calibration)
        {
            long next = sequence + 1;
            _frames[next & 1] = new FrameSnapshot(raw, processed, calibration);
            _aPressed = (raw.Buttons & ControllerButtons.A) != 0;
            Interlocked.Exchange(ref _published, next);
        }

        if (!_enabled) return;
        int generation = _outputGeneration;
        // Compare the full corrected state without rounding. Jitter inside the
        // dead zone can move the preview without creating a new Xbox report.
        if (_reportedGeneration == generation && now - _lastReportMs < HeartbeatMs &&
            processed == _lastReport) return;

        Output!.Submit(processed);
        _lastReport = processed;
        _lastReportMs = now;
        _reportedGeneration = generation;
    }
}
