using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;
using Deadzone.App.Input;
using Deadzone.App.Output;
using Deadzone.App.Services;
using Deadzone.App.Settings;
using Deadzone.Core.Models;
using Deadzone.Core.Processing;

namespace Deadzone.App;

public partial class MainWindow : Window
{
    private readonly SettingsService _settingsService = new();
    private readonly AppSettings _appSettings;
    private readonly ControllerPipeline _pipeline;
    private readonly TrayIconService _tray;
    private readonly DispatcherTimer _timer = new(DispatcherPriority.Background) { Interval = TimeSpan.FromMilliseconds(33) };
    private readonly IdleCalibration _previewCalibration = new();
    private DeadzoneSettings _profile = DeadzoneSettings.Default;
    private readonly HidMaestroOutputFactory _outputs = new();
    private ControllerSession? _device;
    private IReadOnlyList<ControllerSession>? _listed;
    private bool _loading, _busy, _closed;
    private string? _error;
    private (bool active, bool identifying, bool deferred, int outputs, int fault, string? problem)? _lastStatus;
    private int _lastPressed;
    private int _idleShown = -1;

    public MainWindow()
    {
        InitializeComponent();
        Height = Math.Min(Height, SystemParameters.WorkArea.Height);
        Width = Math.Min(Width, SystemParameters.WorkArea.Width);
        _appSettings = _settingsService.Load();
        _pipeline = new ControllerPipeline(new SdlControllerInput(), _outputs.Create,
                                           _settingsService, _appSettings);
        _tray = new TrayIconService(this)
        {
            OnRestoreRequested = RestoreFromTray,
            OnExitRequested = () => Application.Current.Shutdown()
        };

        LeftPanel.SetTitle("Left stick");
        RightPanel.SetTitle("Right stick");
        LeftPanel.TuningChanged += TuningChanged;
        RightPanel.TuningChanged += TuningChanged;
        Delay.ItemsSource = Enumerable.Range(5, 6).Select(i => $"{i} s").ToArray();
        Limit.ItemsSource = Enumerable.Range(1, 30).Select(i => $"{i}%").ToArray();
        Delay.SelectionChanged += (_, _) => TuningChanged();
        Limit.SelectionChanged += (_, _) => TuningChanged();
        SetDevice(null);
        UpdateDevices();
        Tick();

        _timer.Tick += (_, _) => Tick();
        IsVisibleChanged += (_, _) => UpdatePreviewTimer();
        Loaded += Window_Loaded;
        Closing += Window_Closing;
    }

    private void Window_Loaded(object sender, RoutedEventArgs e)
    {
        _tray.Initialize();
        try
        {
            _pipeline.StartMonitoring();
        }
        catch (Exception ex)
        {
            _error = $"Controller input unavailable. {ex.Message}";
        }
        UpdatePreviewTimer();
        RefreshStatus(true);
        if (_appSettings.StartMinimizedToTray &&
            Environment.GetCommandLineArgs().Contains("--startup", StringComparer.OrdinalIgnoreCase))
            HideToTray();
    }

    // The controller pipeline owns sampling, calibration and output. The UI
    // dispatcher need not wake 30 times per second while the window is hidden.
    private void UpdatePreviewTimer()
    {
        bool show = !_closed && IsLoaded && IsVisible && WindowState != WindowState.Minimized;
        if (_timer.IsEnabled == show) return;
        _timer.IsEnabled = show;
        if (show) Tick();
    }

    private void Window_Closing(object? sender, CancelEventArgs e)
    {
        _closed = true;
        _timer.Stop();
        _pipeline.Dispose();
        _outputs.Dispose();
        _settingsService.Save(_appSettings);
        _tray.Dispose();
    }

    private void MainWindow_StateChanged(object? sender, EventArgs e)
    {
        bool max = WindowState == WindowState.Maximized;
        Shell.Margin = new Thickness(max ? 8 : 0);
        Maximize.Content = max ? "\uE923" : "\uE922";
        Maximize.ToolTip = max ? "Restore" : "Maximize";
        if (WindowState == WindowState.Minimized && _appSettings.MinimizeToTray)
            HideToTray();
        UpdatePreviewTimer();
    }

    private void Minimize_Click(object sender, RoutedEventArgs e) => WindowState = WindowState.Minimized;
    private void Maximize_Click(object sender, RoutedEventArgs e) =>
        WindowState = WindowState == WindowState.Maximized ? WindowState.Normal : WindowState.Maximized;
    private void Exit_Click(object sender, RoutedEventArgs e) => Close();

    private void HideToTray()
    {
        _tray.ShowTrayIcon();
        Hide();
    }

    private void RestoreFromTray()
    {
        Show();
        WindowState = WindowState.Normal;
        Activate();
        _tray.RemoveTrayIcon();
    }

    private void SettingsButton_Click(object sender, RoutedEventArgs e)
    {
        new SettingsWindow(_settingsService, _appSettings) { Owner = this }.ShowDialog();
    }

    private void Tick()
    {
        if (_closed || (IsLoaded && (!IsVisible || WindowState == WindowState.Minimized))) return;
        if (!_busy && !ControllerComboBox.IsDropDownOpen) UpdateDevices();
        RefreshStatus();

        if (_device == null)
        {
            var raw = new ControllerState(LeftPanel.PreviewInput, RightPanel.PreviewInput, 0, 0,
                                          ControllerButtons.None, DPadDirection.None);
            var calibration = _previewCalibration.Update(raw, _profile, Environment.TickCount64);
            RenderFrame(raw, DeadzoneProcessor.Apply(raw, _profile, calibration), calibration);
        }
        else if (_device.LatestFrame is { } frame)
            RenderFrame(frame.Raw, frame.Processed, frame.Calibration);
    }

    private void RenderFrame(ControllerState raw, ControllerState output, CalibrationResult calibration)
    {
        LeftPanel.Render(raw.LeftStick, output.LeftStick, calibration.LeftInner, _profile.AutoLimit);
        RightPanel.Render(raw.RightStick, output.RightStick, calibration.RightInner, _profile.AutoLimit);

        int remaining = !_profile.LeftAuto && !_profile.RightAuto ? -2 : calibration.IsCalibrating ? 0
            : Math.Max(1, _profile.IdleSeconds - calibration.QuietMilliseconds / 1000);
        if (remaining == _idleShown) return;
        _idleShown = remaining;
        IdleStatus.Text = remaining switch
        {
            -2 => "Turn on auto-adjust for either stick to use these limits.",
            0 => "Monitoring drift. Movement pauses adjustment.",
            _ when remaining == _profile.IdleSeconds => $"Release both sticks and all controls for {remaining} seconds.",
            _ => $"Waiting for steady input… {remaining} s left"
        };
    }

    private void SetDevice(ControllerSession? device)
    {
        _device = device;
        _lastStatus = null;
        _loading = true;
        _previewCalibration.Reset();
        _profile = device?.CurrentSettings ?? DeadzoneSettings.Default;
        if (device == null && _appSettings.PreferredControllerKey is { } preferred &&
            _appSettings.Controllers.TryGetValue(preferred, out var saved))
            _profile = saved.ToSettings();

        LeftPanel.LoadProfile(_profile.LeftStickDeadzone, _profile.LeftOuterDeadzone, _profile.LeftAuto, device != null);
        RightPanel.LoadProfile(_profile.RightStickDeadzone, _profile.RightOuterDeadzone, _profile.RightAuto, device != null);
        Delay.SelectedIndex = _profile.IdleSeconds - 5;
        Limit.SelectedIndex = (int)Math.Round(_profile.AutoLimit * 100) - 1;
        bool pending = device?.NeedsConfirmation == true;
        PairBanner.Visibility = pending ? Visibility.Visible : Visibility.Collapsed;
        Workspace.MinHeight = pending ? 680 : 646;
        LeftPanel.IsEnabled = RightPanel.IsEnabled = Limit.IsEnabled = Delay.IsEnabled = !pending;
        LeftPanel.Opacity = RightPanel.Opacity = pending ? .6 : 1;
        IdleStatus.Text = pending ? "Identify this controller to enable calibration." : "";
        _loading = false;
        _idleShown = -1;
        _error = null;
        RefreshStatus();
    }

    private void TuningChanged()
    {
        if (_loading || Delay.SelectedIndex < 0 || Limit.SelectedIndex < 0) return;
        _profile = new DeadzoneSettings(LeftPanel.MinimumInner, RightPanel.MinimumInner,
            LeftPanel.OuterZone, RightPanel.OuterZone, LeftPanel.Automatic, RightPanel.Automatic,
            Delay.SelectedIndex + 5, (Limit.SelectedIndex + 1) / 100f).Normalize();
        _idleShown = -1;
        // Preview edits never reach the device or its saved profile.
        if (_device != null) _pipeline.UpdateSettings(_device, _profile);
    }

    private void RefreshStatus(bool force = false)
    {
        bool online = _device?.IsConnected == true;
        bool active = _device?.IsOutputEnabled == true;
        bool pending = _device?.NeedsConfirmation == true;
        bool identifying = pending && _pipeline.Identifying == _device;
        int outputs = 0, pressed = 0, fault = 0;
        if (_listed != null)
        {
            for (int i = 0; i < _listed.Count; ++i)
            {
                var pad = _listed[i];
                if (pad.IsOutputEnabled) ++outputs;
                if (pad.LastError != null) fault = pad.Slot + 1;
                if (pad.APressed)
                    pressed = pad.Slot + 1;
            }
        }

        bool deferred = _pipeline.HasDeferredDevices;
        string? problem = _error ?? _device?.LastError ?? _pipeline.LastError;
        var current = (active, identifying, deferred, outputs, fault, problem);
        bool statusChanged = force || _lastStatus != current;
        if (!statusChanged && _lastPressed == pressed) return;
        _lastPressed = pressed;
        // An A press changes just the footer. Leave the controller list and
        // output controls intact during play.
        UpdateFooter(problem, fault, pressed, pending, deferred, online);
        if (!statusChanged) return;
        _lastStatus = current;

        if (_listed != null && _listed.Count == ControllerComboBox.Items.Count)
        {
            for (int i = 0; i < _listed.Count; ++i)
            {
                var pad = _listed[i];
                string state = pad.NeedsConfirmation ? "Identify" : pad.LastError != null ? "Check output"
                    : pad.IsOutputEnabled ? "Output on" : "Output off";
                var item = (ComboBoxItem)ControllerComboBox.Items[i];
                item.Content = $"{pad.Label}  ·  {state}";
            }
        }
        ConnectionDot.Fill = (Brush)FindResource(online ? "BrushAccent" : "RawBrush");
        ConnectionText.Text = pending ? "Unassigned" : online ? _device!.Descriptor!.ConnectionLabel : "Preview only";
        ControllerComboBox.IsEnabled = !_busy && _listed?.Count > 0;
        OutputButton.IsEnabled = (online || pending) && !_busy;
        OutputButton.Style = (Style)FindResource(active || identifying ? typeof(Button) : "Primary");
        OutputButton.ToolTip = pending ? "Assign the selected profile to a physical controller."
            : !online ? "Connect a controller to start virtual output."
            : active ? $"Stop output for Pad {_device!.Slot + 1}."
            : $"Start virtual output for Pad {_device!.Slot + 1}. This initializes HIDMaestro.";
        OutputIcon.Text = active || identifying ? "\uE71A" : pending ? "\uE7FC" : "\uE768";
        OutputText.Text = _busy ? "Please wait…" : identifying ? "Cancel" : pending ? "Identify pad"
            : active ? "Stop output" : "Start output";
        if (pending)
            PairHint.Text = identifying
                ? $"Release A on all unassigned pads. Then press A only on the controller for Pad {_device!.Slot + 1}."
                : $"No unique device ID. Choose Identify pad to confirm the controller for Pad {_device!.Slot + 1}.";
        OutputState.Text = outputs switch { 0 => "Output off", 1 => "1 output active", _ => $"{outputs} outputs active" };
        OutputState.Foreground = (Brush)FindResource(outputs > 0 ? "BrushAccent" : "BrushTextSecondary");
    }

    private void UpdateFooter(string? problem, int fault, int pressed, bool pending, bool deferred, bool online)
    {
        Status.Foreground = (Brush)FindResource(problem != null || fault > 0 ? "RawBrush" : "BrushTextSecondary");
        Status.Text = problem ?? (fault > 0 ? $"Select Pad {fault} to check its output error."
            : pressed > 0 ? $"A pressed on Pad {pressed}."
            : pending ? "Each profile keeps its own stick settings. Other pads keep running."
            : deferred ? "Missing a pad? Stop all outputs, wait two seconds, then refresh."
            : _listed?.Count > 1 ? "Hold A to see the pad number. Changing selection keeps other outputs running."
            : online ? "Changes save automatically for this controller."
            : "Drag inside either circle to preview. Connect a controller to save settings.");
    }

    private void UpdateDevices()
    {
        var available = _pipeline.Sessions;
        if (ReferenceEquals(available, _listed)) return;
        _listed = available;
        string? preferred = _device?.ProfileKey ?? _appSettings.PreferredControllerKey;
        var selected = available.FirstOrDefault(p => StringComparer.OrdinalIgnoreCase.Equals(p.ProfileKey, preferred))
            ?? available.FirstOrDefault();

        _loading = true;
        ControllerComboBox.Items.Clear();
        if (available.Count == 0)
        {
            string label = "No controller connected";
            if (preferred != null && _appSettings.Controllers.TryGetValue(preferred, out var pref)
                && !string.IsNullOrWhiteSpace(pref.DisplayName))
                label = $"{pref.DisplayName}  ·  Disconnected";
            ControllerComboBox.Items.Add(new ComboBoxItem { Content = label, IsEnabled = false });
            ControllerComboBox.SelectedIndex = 0;
        }
        foreach (var pad in available)
        {
            var item = new ComboBoxItem { Content = pad.Label, Tag = pad };
            ControllerComboBox.Items.Add(item);
            if (selected == pad) ControllerComboBox.SelectedItem = item;
        }
        _loading = false;
        if (selected != _device) SetDevice(selected);
        RefreshStatus(true);
    }

    private void Refresh_Click(object sender, RoutedEventArgs e) => _pipeline.RefreshAvailableControllers();

    private void ControllerComboBox_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_busy || _loading || ControllerComboBox.SelectedItem is not ComboBoxItem { Tag: ControllerSession pad }
            || pad == _device || !_pipeline.Sessions.Contains(pad)) return;
        _pipeline.CancelIdentification();
        _appSettings.PreferredControllerKey = pad.ProfileKey;
        _settingsService.RequestSave(_appSettings);
        SetDevice(pad);
    }

    private async void Output_Click(object sender, RoutedEventArgs e)
    {
        if (_busy || _device is not { } pad) return;
        if (pad.NeedsConfirmation)
        {
            if (_pipeline.Identifying == pad) _pipeline.CancelIdentification();
            else _pipeline.BeginIdentification(pad);
            RefreshStatus(true);
            return;
        }
        _busy = true;
        _error = null;
        RefreshStatus(true);
        try
        {
            if (pad.IsOutputEnabled) await _pipeline.DisableOutputAsync(pad);
            else await _pipeline.EnableOutputAsync(pad);
        }
        catch (Exception ex) { _error = ex.Message; }
        finally
        {
            _busy = false;
            if (!_closed) RefreshStatus(true);
        }
    }
}
