using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Deadzone.App.Input;
using Deadzone.App.Output;
using Deadzone.App.Settings;
using Deadzone.Core.Models;
using Deadzone.Core.Processing;

namespace Deadzone.App.Services;

public sealed class ControllerPipeline : IDisposable
{
    private readonly IControllerInput _input;
    private readonly IVirtualController _output;
    private readonly SettingsService _settingsService;
    // A controller switch must not split reading, calibrating and submitting a frame.
    private readonly SemaphoreSlim _controllerGate = new(1, 1);
    private readonly IdleCalibration _calibration = new();
    private readonly object _lock = new();

    private AppSettings _appSettings;
    private DeadzoneSettings _deadzoneSettings = DeadzoneSettings.Default;
    private FrameSnapshot? _latestFrame;

    private volatile bool _isInitialized;
    private volatile bool _isVirtualReady;
    private volatile bool _isOutputEnabled;
    private volatile bool _isControllerConnected;
    private volatile string _controllerName = string.Empty;
    private volatile string? _lastError;

    private CancellationTokenSource? _cts;
    private Task? _monitoringTask;
    private bool _disposed;

    public ControllerPipeline(IControllerInput input, IVirtualController output, SettingsService settingsService, AppSettings appSettings)
    {
        _input           = input           ?? throw new ArgumentNullException(nameof(input));
        _output          = output          ?? throw new ArgumentNullException(nameof(output));
        _settingsService = settingsService ?? throw new ArgumentNullException(nameof(settingsService));
        _appSettings     = appSettings     ?? throw new ArgumentNullException(nameof(appSettings));
    }

    // ── Observable state ─────────────────────────────────────────────────────

    public FrameSnapshot? LatestFrame => Volatile.Read(ref _latestFrame);
    public DeadzoneSettings CurrentSettings => Volatile.Read(ref _deadzoneSettings);
    public bool IsControllerConnected => _isControllerConnected;
    public string ControllerName     => _controllerName;
    public string? LastError         => _lastError;
    public bool IsOutputEnabled      => _isOutputEnabled;
    public bool IsVirtualReady       => _isVirtualReady;

    public IReadOnlyList<ControllerDescriptor> AvailableControllers => _input.AvailableControllers;
    public ControllerDescriptor? CurrentDescriptor                  => _isControllerConnected ? _input.CurrentDescriptor : null;

    // ── Lifecycle ────────────────────────────────────────────────────────────

    public void Initialize()
    {
        // Preview and calibration do not need a virtual controller or its driver.
        _input.Initialize();
        _isInitialized = true;
    }

    public void StartMonitoring()
    {
        lock (_lock)
        {
            if (_disposed || _monitoringTask != null)
                return;

            _cts = new CancellationTokenSource();
            _monitoringTask = Task.Run(() => MonitorLoopAsync(_cts.Token));
        }
    }

    // ── Settings ─────────────────────────────────────────────────────────────

    public void UpdateSettings(DeadzoneSettings settings)
    {
        if (settings == null) throw new ArgumentNullException(nameof(settings));
        Volatile.Write(ref _deadzoneSettings, settings.Normalize());
    }

    public void UpdateAppSettings(AppSettings appSettings)
    {
        if (appSettings == null) throw new ArgumentNullException(nameof(appSettings));
        Volatile.Write(ref _appSettings, appSettings);
    }

    public void SaveDeadzoneForCurrentController(DeadzoneSettings settings)
    {
        var descriptor = CurrentDescriptor;
        if (descriptor == null) return;

        var appSettings = Volatile.Read(ref _appSettings);
        appSettings.Controllers[descriptor.Key] = ControllerDeadzoneSettings.FromSettings(descriptor.DisplayName, settings);
        _settingsService.RequestSave(appSettings);
    }

    // ── Controller switching ─────────────────────────────────────────────────

    /// <summary>
    /// Enumerates available controllers. Call from UI thread to refresh the dropdown.
    /// </summary>
    public IReadOnlyList<ControllerDescriptor> RefreshAvailableControllers()
    {
        return _input.EnumerateControllers();
    }

    /// <summary>
    /// Switch to the controller with the given key. If output is active it is
    /// stopped first; the pipeline remains disabled after switching.
    /// </summary>
    public async Task<(bool Success, string? Error, DeadzoneSettings LoadedDeadzone)> SwitchControllerAsync(string targetKey)
    {
        await _controllerGate.WaitAsync().ConfigureAwait(false);
        try
        {
            Disconnect();
            if (!TryConnect(targetKey, out var error))
                return (false, error ?? "Could not open controller.", DeadzoneSettings.Default);
            return (true, null, CurrentSettings);
        }
        finally
        {
            _controllerGate.Release();
        }
    }

    // ── Virtual output ───────────────────────────────────────────────────────

    public async Task<bool> EnableOutputAsync()
    {
        await _controllerGate.WaitAsync().ConfigureAwait(false);
        try
        {
            if (!_isInitialized)
            {
                _lastError = "Controller input is not initialized.";
                return false;
            }

            if (!_isControllerConnected || !_input.IsOpen || !_input.IsConnected)
            {
                _lastError = "No physical controller detected.";
                return false;
            }

            if (_isOutputEnabled)
                return true;

            _lastError = null;

            try
            {
                await Task.Run(() =>
                {
                    if (!_isVirtualReady)
                    {
                        _output.Initialize();
                        _isVirtualReady = true;
                    }
                    if (!_input.IsConnected)
                        throw new InvalidOperationException("The physical controller disconnected.");
                    _output.Start();
                }).ConfigureAwait(false);
                _isOutputEnabled = true;
                return true;
            }
            catch (Exception ex)
            {
                _isOutputEnabled = false;
                if (_isVirtualReady)
                    StopOutput();
                _lastError = $"Could not enable virtual output: {ex.Message}";
                return false;
            }
        }
        finally
        {
            _controllerGate.Release();
        }
    }

    public async Task DisableOutputAsync()
    {
        await _controllerGate.WaitAsync().ConfigureAwait(false);
        try
        {
            if (_isOutputEnabled)
            {
                _isOutputEnabled = false;
                await Task.Run(StopOutput).ConfigureAwait(false);
            }
        }
        finally
        {
            _controllerGate.Release();
        }
    }

    // ── Monitoring ───────────────────────────────────────────────────────────

    public async Task StopMonitoringAsync()
    {
        Task? taskToWait = null;
        lock (_lock)
        {
            if (_cts != null)
            {
                _cts.Cancel();
                taskToWait = _monitoringTask;
            }
        }

        if (taskToWait != null)
        {
            try   { await taskToWait.ConfigureAwait(false); }
            catch (OperationCanceledException) { /* expected */ }
            catch (Exception ex) { _lastError = ex.Message; }
        }

        await _controllerGate.WaitAsync().ConfigureAwait(false);
        try
        {
            Disconnect();
        }
        finally
        {
            _controllerGate.Release();
        }

        lock (_lock)
        {
            _cts?.Dispose();
            _cts = null;
            _monitoringTask = null;
        }
    }

    public void Dispose()
    {
        lock (_lock)
        {
            if (_disposed) return;
            _disposed = true;
        }

        try   { StopMonitoringAsync().GetAwaiter().GetResult(); }
        catch { /* suppress */ }

        _controllerGate.Wait();
        try
        {
            _output.Dispose();
            _input.Dispose();
        }
        finally
        {
            _controllerGate.Release();
            _controllerGate.Dispose();
        }
    }

    // ── Private helpers ──────────────────────────────────────────────────────

    private void StopOutput()
    {
        try { _output.Stop(); }
        catch (Exception ex) { _lastError = ex.Message; }
    }

    // The following operations run under _controllerGate. Reset the idle window
    // even when reopening the same device so old samples cannot cross sessions.
    private void Disconnect()
    {
        _isControllerConnected = false;
        _controllerName = string.Empty;
        Volatile.Write(ref _latestFrame, null);
        _calibration.Reset();
        if (_isOutputEnabled)
        {
            _isOutputEnabled = false;
            StopOutput();
        }
        _input.Close();
    }

    private bool TryConnect(string? targetKey, out string? error)
    {
        try
        {
            if (!_input.TryOpen(targetKey, out error))
                return false;

            var descriptor = _input.CurrentDescriptor
                ?? throw new InvalidOperationException("Missing controller information.");
            var appSettings = Volatile.Read(ref _appSettings);
            appSettings.Controllers.TryGetValue(descriptor.Key, out var profile);
            var settings = profile?.ToSettings() ?? DeadzoneSettings.Default;
            if (appSettings.PreferredControllerKey != descriptor.Key || profile?.DisplayName != descriptor.DisplayName)
            {
                appSettings.PreferredControllerKey = descriptor.Key;
                appSettings.Controllers[descriptor.Key] = ControllerDeadzoneSettings.FromSettings(descriptor.DisplayName, settings);
                _settingsService.RequestSave(appSettings);
            }

            Volatile.Write(ref _deadzoneSettings, settings);
            _controllerName = _input.ControllerName;
            _lastError = null;
            _isControllerConnected = true;
            return true;
        }
        catch (Exception ex)
        {
            Disconnect();
            error = ex.Message;
            return false;
        }
    }

    private async Task MonitorLoopAsync(CancellationToken token)
    {
        var pollInterval = TimeSpan.FromMilliseconds(4);
        var reconnectInterval = TimeSpan.FromMilliseconds(500);
        long lastDiscovery = Environment.TickCount64;
        using var timer = new PeriodicTimer(pollInterval);

        while (!token.IsCancellationRequested)
        {
            await _controllerGate.WaitAsync(token).ConfigureAwait(false);
            try
            {
                if (!_isControllerConnected)
                {
                    // Read the current preference on every retry, including after a manual switch.
                    var preferredKey = Volatile.Read(ref _appSettings).PreferredControllerKey;
                    if (!TryConnect(preferredKey, out var error) &&
                        error is not (null or "No controller detected." or "Preferred controller not found."))
                        _lastError = error;
                }

                if (_isControllerConnected)
                    ProcessFrame(ref lastDiscovery);
            }
            catch (Exception ex)
            {
                Disconnect();
                _lastError = ex.Message;
            }
            finally
            {
                _controllerGate.Release();
            }

            var interval = _isControllerConnected ? pollInterval : reconnectInterval;
            if (timer.Period != interval)
                timer.Period = interval;
            if (!await timer.WaitForNextTickAsync(token).ConfigureAwait(false))
                break;
        }
    }

    private void ProcessFrame(ref long lastDiscovery)
    {
        long now = Environment.TickCount64;
        if (!_isOutputEnabled && now - lastDiscovery >= 750)
        {
            lastDiscovery = now;
            _input.EnumerateControllers();
        }

        if (!_input.IsConnected || !_input.TryRead(out var raw))
        {
            Disconnect();
            return;
        }

        var settings = CurrentSettings;
        var calibration = _calibration.Update(raw, settings, Environment.TickCount64);
        var processed = DeadzoneProcessor.Apply(raw, settings, calibration);

        // Keep submitting to the virtual device at the polling rate. An unchanged
        // preview needs no new immutable snapshot while the controller rests.
        var previous = LatestFrame;
        if (previous == null || previous.Raw != raw || previous.Processed != processed ||
            previous.Calibration != calibration)
            Volatile.Write(ref _latestFrame, new FrameSnapshot(raw, processed, calibration));

        if (!_isOutputEnabled) return;
        try
        {
            _output.Submit(processed);
        }
        catch (Exception ex)
        {
            _isOutputEnabled = false;
            StopOutput();
            _lastError = $"Virtual controller output failed: {ex.Message}";
        }
    }
}
