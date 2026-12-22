using System;
using System.Collections.Concurrent;

namespace Deadzone.App.Settings;

public sealed class AppSettings
{
    public string? PreferredControllerKey { get; set; }
    public bool StartWithWindows { get; set; } = false;
    public bool StartMinimizedToTray { get; set; } = false;
    public bool MinimizeToTray { get; set; } = false;
    // The controller monitor, UI and debounced JSON writer share this collection.
    public ConcurrentDictionary<string, ControllerDeadzoneSettings> Controllers { get; set; } = new(StringComparer.OrdinalIgnoreCase);
}
