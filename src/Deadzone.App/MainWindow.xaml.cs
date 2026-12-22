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
    private ControllerDescriptor? _device;
    private IReadOnlyList<ControllerDescriptor>? _listed;
    private bool _loading, _busy, _closed;
    private string? _error, _lastPipelineError;
    private bool? _outputShown;
    private int _idleShown = -1;

    public MainWindow()
    {
        InitializeComponent();
        Height = Math.Min(Height, SystemParameters.WorkArea.Height);
        Width = Math.Min(Width, SystemParameters.WorkArea.Width);
        _appSettings = _settingsService.Load();
        _pipeline = new ControllerPipeline(new SdlControllerInput(), new HidMaestroVirtualController(),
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
        Loaded += Window_Loaded;
        Closing += Window_Closing;
    }

    private void Window_Loaded(object sender, RoutedEventArgs e)
    {
        _tray.Initialize();
        try
        {
            _pipeline.Initialize();
            _pipeline.StartMonitoring();
        }
        catch (Exception ex)
        {
            _error = $"Controller input unavailable. {ex.Message}";
        }
        _timer.Start();
        RefreshStatus();
        if (_appSettings.StartMinimizedToTray &&
            Environment.GetCommandLineArgs().Contains("--startup", StringComparer.OrdinalIgnoreCase))
            HideToTray();
    }

    private void Window_Closing(object? sender, CancelEventArgs e)
    {
        _closed = true;
        _timer.Stop();
        _pipeline.Dispose();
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
        _pipeline.UpdateAppSettings(_appSettings);
    }

    private void Tick()
    {
        if (_closed) return;
        var device = _pipeline.CurrentDescriptor;
        if (!ReferenceEquals(_device, device)) SetDevice(device);
        if (_outputShown != _pipeline.IsOutputEnabled || _lastPipelineError != _pipeline.LastError)
            RefreshStatus();
        if (!_busy && !ControllerComboBox.IsDropDownOpen) UpdateDevices();

        // Input processing and calibration continue in the pipeline when the UI is hidden.
        if (IsLoaded && (!IsVisible || WindowState == WindowState.Minimized)) return;
        if (_device == null)
        {
            var raw = new ControllerState(LeftPanel.PreviewInput, RightPanel.PreviewInput, 0, 0,
                                          ControllerButtons.None, DPadDirection.None);
            var calibration = _previewCalibration.Update(raw, _profile, Environment.TickCount64);
            RenderFrame(raw, DeadzoneProcessor.Apply(raw, _profile, calibration), calibration);
        }
        else if (_pipeline.LatestFrame is { } frame)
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

    private void SetDevice(ControllerDescriptor? device)
    {
        _device = device;
        _listed = null;
        _loading = true;
        _previewCalibration.Reset();
        _profile = device != null ? _pipeline.CurrentSettings : DeadzoneSettings.Default;
        if (device == null && _appSettings.PreferredControllerKey is { } preferred &&
            _appSettings.Controllers.TryGetValue(preferred, out var saved))
            _profile = saved.ToSettings();

        LeftPanel.LoadProfile(_profile.LeftStickDeadzone, _profile.LeftOuterDeadzone, _profile.LeftAuto, device != null);
        RightPanel.LoadProfile(_profile.RightStickDeadzone, _profile.RightOuterDeadzone, _profile.RightAuto, device != null);
        Delay.SelectedIndex = _profile.IdleSeconds - 5;
        Limit.SelectedIndex = (int)Math.Round(_profile.AutoLimit * 100) - 1;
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
        if (_device != null && ReferenceEquals(_device, _pipeline.CurrentDescriptor))
        {
            _pipeline.UpdateSettings(_profile);
            _pipeline.SaveDeadzoneForCurrentController(_profile);
        }
    }

    private void RefreshStatus()
    {
        bool online = _device != null;
        bool active = _pipeline.IsOutputEnabled;
        _outputShown = active;
        _lastPipelineError = _pipeline.LastError;
        ConnectionDot.Fill = (Brush)FindResource(online ? "BrushAccent" : "RawBrush");
        ConnectionText.Text = online ? _device!.ConnectionLabel : "Preview only";
        ControllerComboBox.IsEnabled = !_busy && ControllerComboBox.Items.Count > 0;
        OutputButton.IsEnabled = online && !_busy;
        OutputButton.Style = (Style)FindResource(active ? typeof(Button) : "Primary");
        OutputButton.ToolTip = !online ? "Connect a controller to start virtual output." :
            active ? "Stop the virtual controller." : "Start the virtual Xbox controller. This initializes the HIDMaestro driver.";
        OutputIcon.Text = active ? "\uE71A" : "\uE768";
        OutputText.Text = _busy ? "Please wait…" : active ? "Stop output" : "Start output";
        OutputState.Text = active ? "Output active" : "Output off";
        OutputState.Foreground = (Brush)FindResource(active ? "BrushAccent" : "BrushTextSecondary");
        string? problem = _error ?? _lastPipelineError;
        Status.Foreground = (Brush)FindResource(problem != null ? "RawBrush" : "BrushTextSecondary");
        Status.Text = problem ?? (online
            ? "Changes save automatically for this controller."
            : "Drag inside either circle to preview. Connect a controller to save settings.");
    }

    private void UpdateDevices()
    {
        var available = _pipeline.AvailableControllers;
        if (ReferenceEquals(available, _listed)) return;
        var previous = _listed;
        _listed = available;
        if (previous != null && previous.SequenceEqual(available)) return;

        _loading = true;
        ControllerComboBox.Items.Clear();
        string? preferred = _appSettings.PreferredControllerKey;
        int selected = -1;
        if (_device == null)
        {
            string label = "No controller connected";
            if (preferred != null && _appSettings.Controllers.TryGetValue(preferred, out var pref)
                && !string.IsNullOrWhiteSpace(pref.DisplayName))
                label = $"{pref.DisplayName}  ·  Disconnected";
            else if (available.Count > 0) label = "Choose a controller";
            ControllerComboBox.Items.Add(new ComboBoxItem { Content = label, IsEnabled = false });
            selected = 0;
        }
        foreach (var device in available)
        {
            if (_device?.InstanceId == device.InstanceId) selected = ControllerComboBox.Items.Count;
            ControllerComboBox.Items.Add(new ComboBoxItem { Content = device.DisplayName, Tag = device.Key });
        }
        ControllerComboBox.SelectedIndex = selected;
        ControllerComboBox.IsEnabled = !_busy && available.Count > 0;
        _loading = false;
    }

    private void Refresh_Click(object sender, RoutedEventArgs e)
    {
        if (_busy) return;
        try
        {
            _pipeline.RefreshAvailableControllers();
            _listed = null;
            UpdateDevices();
        }
        catch (Exception ex) { _error = ex.Message; RefreshStatus(); }
    }

    private async void ControllerComboBox_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_busy || _loading || ControllerComboBox.SelectedItem is not ComboBoxItem { Tag: string key }
            || string.Equals(key, _device?.Key, StringComparison.OrdinalIgnoreCase)) return;
        _busy = true;
        RefreshStatus();
        try
        {
            var result = await _pipeline.SwitchControllerAsync(key);
            if (_closed) return;
            SetDevice(_pipeline.CurrentDescriptor);
            if (!result.Success) _error = result.Error ?? "Unable to switch controller.";
        }
        catch (Exception ex) { _error = ex.Message; }
        finally
        {
            _busy = false;
            _listed = null;
            if (!_closed) { RefreshStatus(); UpdateDevices(); }
        }
    }

    private async void Output_Click(object sender, RoutedEventArgs e)
    {
        if (_busy || _device == null) return;
        _busy = true;
        _error = null;
        RefreshStatus();
        try
        {
            if (_pipeline.IsOutputEnabled) await _pipeline.DisableOutputAsync();
            else await _pipeline.EnableOutputAsync();
        }
        catch (Exception ex) { _error = ex.Message; }
        finally
        {
            _busy = false;
            if (!_closed) RefreshStatus();
        }
    }
}
