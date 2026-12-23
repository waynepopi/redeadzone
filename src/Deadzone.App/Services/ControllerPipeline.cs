using Deadzone.App.Input;
using Deadzone.App.Output;
using Deadzone.App.Settings;
using Deadzone.Core.Models;

namespace Deadzone.App.Services;

/// <summary>One input thread, independent per-pad processing, serialized driver lifecycle.</summary>
public sealed class ControllerPipeline : IDisposable
{
    private readonly IControllerInput _input;
    private readonly Func<int, IVirtualController> _createOutput;
    private readonly SettingsService _store;
    private readonly AppSettings _settings;
    private readonly ControllerProfiles _profiles;
    private readonly object _sync = new();
    private readonly AutoResetEvent _wake = new(false);
    private Thread? _thread;
    private volatile bool _stopping;
    private int _scanRequested;
    private volatile string? _error;
    private volatile ControllerSession[] _sessions = [];
    private volatile ControllerSession? _identifying;
    private bool _released;
    private ControllerDescriptor[] _devices = [];
    private ControllerDescriptor[] _unassigned = [];
    private Task _outputQueue = Task.CompletedTask;
    private int _guardCount;

    public ControllerPipeline(IControllerInput input, Func<int, IVirtualController> createOutput,
        SettingsService store, AppSettings settings)
    {
        _input = input;
        _createOutput = createOutput;
        _store = store;
        _settings = settings;
        _profiles = new(settings, store);
    }

    public IReadOnlyList<ControllerSession> Sessions => _sessions;
    public ControllerSession? Identifying => _identifying;
    public bool HasDeferredDevices => _input.HasDeferredDevices;
    public string? LastError => _error;

    public void StartMonitoring()
    {
        lock (_sync)
        {
            ObjectDisposedException.ThrowIf(_stopping, this);
            if (_thread != null) return;
            _thread = new Thread(Monitor) { IsBackground = true, Name = "Deadzone input" };
            _thread.Start();
        }
    }

    public void RefreshAvailableControllers()
    {
        lock (_sync)
        {
            if (_stopping) return;
            Interlocked.Exchange(ref _scanRequested, 1);
            _wake.Set();
        }
    }

    public bool UpdateSettings(ControllerSession session, DeadzoneSettings settings)
    {
        lock (_sync)
        {
            if (!Current(session)) return false;
            session.Configure(settings.Normalize());
            _settings.Controllers[session.ProfileKey] =
                ControllerDeadzoneSettings.FromSettings(session.Name, session.CurrentSettings);
            _store.RequestSave(_settings);
            return true;
        }
    }

    private bool Current(ControllerSession session) =>
        !_stopping && session.IsConnected && _sessions.Contains(session);

    public bool BeginIdentification(ControllerSession session)
    {
        lock (_sync)
        {
            if (_stopping || !session.NeedsConfirmation || !_sessions.Contains(session)) return false;
            _released = false;
            _identifying = session;
            _wake.Set();
            return true;
        }
    }

    public void CancelIdentification()
    {
        lock (_sync) _identifying = null;
    }

    private void Monitor()
    {
        try
        {
            bool initialized = false;
            long nextScan = 0;
            while (!_stopping)
            {
                try
                {
                    if (!initialized)
                    {
                        _input.Initialize();
                        initialized = true;
                    }
                    _input.Update();
                    long now = Environment.TickCount64;
                    if (Interlocked.Exchange(ref _scanRequested, 0) != 0 || now >= nextScan)
                    {
                        nextScan = now + 600;
                        try
                        {
                            var found = _input.EnumerateControllers().Where(d => d.IsConnected).ToArray();
                            if (!_devices.SequenceEqual(found)) Reconcile(found);
                            _error = null;
                        }
                        catch (Exception ex)
                        {
                            // A failed scan should not interrupt existing connections.
                            _error = $"Could not refresh controllers. {ex.Message}";
                        }
                    }
                    Poll(Environment.TickCount64);
                    // With no assigned pad there is nothing to sample until
                    // discovery, a user refresh or an identification request.
                    int wait = _identifying != null || _devices.Length > _unassigned.Length
                        ? 4 : (int)Math.Clamp(nextScan - Environment.TickCount64, 1, 600);
                    _wake.WaitOne(wait);
                }
                catch (Exception ex)
                {
                    _error = $"Controller input unavailable. {ex.Message}";
                    Reconcile([]);
                    nextScan = 0;
                    _wake.WaitOne(1000);
                }
            }
        }
        finally
        {
            Reconcile([]);
            _outputQueue.GetAwaiter().GetResult();
            _input.Dispose();
        }
    }

    private void Poll(long now)
    {
        foreach (var session in _sessions)
        {
            if (session.Descriptor is not { } pad) continue;
            if (!TryRead(pad, out var raw)) continue;
            try { session.Process(raw, now); }
            catch (Exception ex)
            {
                lock (_sync)
                {
                    session.Disable();
                    session.Fail($"Output stopped. {ex.Message}");
                    Enqueue(() => Stop(session));
                }
            }
        }
        if (_identifying != null) CheckIdentification();
    }

    private bool TryRead(ControllerDescriptor device, out ControllerState state)
    {
        try
        {
            if (_input.TryRead(device.InstanceId, out state)) return true;
        }
        catch (Exception ex)
        {
            _error = $"Lost input from {device.DisplayName}. {ex.Message}";
        }
        Remove(device.InstanceId);
        state = default;
        return false;
    }

    private void Remove(uint id) => Reconcile(_devices.Where(d => d.InstanceId != id).ToArray());

    private void Reconcile(ControllerDescriptor[] devices, ControllerSession? choice = null,
        ControllerDescriptor? pressed = null)
    {
        lock (_sync)
        {
            var next = _profiles.Match(devices, _sessions, choice, pressed);
            foreach (var old in _sessions)
            {
                if (next.Contains(old)) continue;
                old.Retire();
                if (old.Descriptor != null) Enqueue(() => Stop(old, dispose: true));
            }
            _devices = devices;
            _unassigned = devices.Where(d => !next.Any(s => s.Descriptor?.InstanceId == d.InstanceId)).ToArray();
            _released = false;
            if (_identifying != null && !next.Contains(_identifying)) _identifying = null;
            if (!_sessions.SequenceEqual(next)) _sessions = next;
        }
    }

    private void CheckIdentification()
    {
        lock (_sync)
        {
            var choice = _identifying;
            if (choice == null) return;
            ControllerDescriptor? pressed = null;
            foreach (var device in _unassigned)
            {
                if (!StringComparer.OrdinalIgnoreCase.Equals(device.Key, choice.Model)) continue;
                if (!TryRead(device, out var sample)) return;
                if ((sample.Buttons & ControllerButtons.A) == 0) continue;
                if (pressed != null)
                {
                    // Simultaneous presses are ambiguous. Require a fresh release.
                    _released = false;
                    return;
                }
                pressed = device;
            }

            if (pressed == null) _released = true;
            else if (_released)
            {
                _identifying = null;
                Reconcile(_devices, choice, pressed);
            }
        }
    }

    // The queue orders teardown before slot reuse. Slow driver setup never
    // holds the topology lock or pauses polling of already-active pads.
    private Task<bool> Enqueue(Func<bool> operation)
    {
        var next = _outputQueue.ContinueWith(_ => operation(), CancellationToken.None,
            TaskContinuationOptions.None, TaskScheduler.Default);
        _outputQueue = next;
        return next;
    }

    public Task<bool> EnableOutputAsync(ControllerSession session)
    {
        lock (_sync)
            return Current(session) ? Enqueue(() => Start(session)) : Task.FromResult(false);
    }

    public Task DisableOutputAsync(ControllerSession session)
    {
        lock (_sync)
            return Current(session) ? Enqueue(() => Stop(session)) : Task.CompletedTask;
    }

    private bool Start(ControllerSession session)
    {
        if (_stopping || !session.IsConnected) return false;
        if (session.IsOutputEnabled) return true;
        try
        {
            var output = session.Output ??= _createOutput(session.Slot);
            if (!output.IsInitialized) output.Initialize();
            if (_stopping || !session.IsConnected) return false;
            if (!session.Guarded)
            {
                if (_guardCount == 0) _input.SetOutputActive(true);
                ++_guardCount;
                session.Guarded = true;
            }
            output.Start();
            lock (_sync)
            {
                if (Current(session))
                {
                    session.Enable();
                    return true;
                }
            }
        }
        catch (Exception ex) { session.Fail($"Unable to start output. {ex.Message}"); }
        Stop(session);
        return false;
    }

    private bool Stop(ControllerSession session, bool dispose = false)
    {
        session.Disable();
        try { session.Output?.Stop(); }
        catch (Exception ex) { session.Fail($"Unable to stop output. {ex.Message}"); }
        if (dispose)
        {
            try { session.Output?.Dispose(); }
            catch (Exception ex) { session.Fail(ex.Message); }
            session.Output = null;
        }
        if (session.Guarded)
        {
            session.Guarded = false;
            if (--_guardCount == 0) _input.SetOutputActive(false);
        }
        return true;
    }

    public void Dispose()
    {
        lock (_sync)
        {
            if (_stopping) return;
            _stopping = true;
            _wake.Set();
        }
        if (_thread == null) _input.Dispose();
        else _thread.Join();
        _wake.Dispose();
    }
}
