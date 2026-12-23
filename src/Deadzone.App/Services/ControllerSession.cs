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
    private volatile FrameSnapshot? _frame;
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
    public FrameSnapshot? LatestFrame => _frame;
    public string? LastError => _error;

    // Only lifecycle operations create or dispose an output. The input loop reads it
    // after Enabled becomes true, without waiting for other pads to initialize.
    internal IVirtualController? Output;
    internal bool Guarded;
    internal void Configure(DeadzoneSettings settings) => _settings = settings;
    internal void Fail(string message) => _error = message;
    internal void Enable() { _error = null; _enabled = true; }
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
        _frame = null;
        _retired = true;
    }

    internal void Process(ControllerState raw, long now)
    {
        var settings = _settings;
        var calibration = _calibration.Update(raw, settings, now);
        var processed = DeadzoneProcessor.Apply(raw, settings, calibration);
        var old = _frame;
        if (old == null || old.Raw != raw || old.Processed != processed || old.Calibration != calibration)
            _frame = new FrameSnapshot(raw, processed, calibration);
        if (_enabled) Output?.Submit(processed);
    }
}
