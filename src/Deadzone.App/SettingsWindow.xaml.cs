using System.Windows;
using Deadzone.App.Services;
using Deadzone.App.Settings;

namespace Deadzone.App;

public partial class SettingsWindow : Window
{
    private readonly SettingsService _service;
    private readonly AppSettings _settings;

    public SettingsWindow(SettingsService service, AppSettings settings)
    {
        InitializeComponent();
        _service = service;
        _settings = settings;
        _settings.StartWithWindows = StartupTaskService.IsStartupTaskEnabled();
        StartWithWindowsCheckBox.IsChecked = _settings.StartWithWindows;
        StartMinimizedCheckBox.IsChecked = settings.StartMinimizedToTray;
        MinimizeToTrayCheckBox.IsChecked = settings.MinimizeToTray;
    }

    private void Startup_Click(object sender, RoutedEventArgs e)
    {
        bool enabled = StartWithWindowsCheckBox.IsChecked == true;
        if (!StartupTaskService.SetStartupTask(enabled, out string? error))
        {
            // Restoring the toggle must not dispatch another Task Scheduler request.
            StartWithWindowsCheckBox.IsChecked = _settings.StartWithWindows;
            MessageBox.Show(this, error ?? "Windows could not change the startup task.",
                            "Startup setting unchanged", MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }
        _settings.StartWithWindows = enabled;
        _service.RequestSave(_settings);
    }

    private void Tray_Click(object sender, RoutedEventArgs e)
    {
        _settings.StartMinimizedToTray = StartMinimizedCheckBox.IsChecked == true;
        _settings.MinimizeToTray = MinimizeToTrayCheckBox.IsChecked == true;
        _service.RequestSave(_settings);
    }
}
