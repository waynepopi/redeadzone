using System;
using System.Collections.Concurrent;

namespace Deadzone.App.Settings;

public sealed class AppSettings
{
    public string? PreferredControllerKey { get; set; }
    public bool StartWithWindows { get; set; } = false;
    public bool StartMinimizedToTray { get; set; } = false;
    public bool MinimizeToTray { get; set; } = false;
    // A model enters this collection only after its pads have proved ambiguous.
    // Its selectable profiles survive reordered connections, but live IDs do not.
    public ConcurrentDictionary<string, string[]> PairingProfiles { get; set; } = new(StringComparer.OrdinalIgnoreCase);
    public ConcurrentDictionary<string, int> OutputSlots { get; set; } = new(StringComparer.OrdinalIgnoreCase);
    // The controller monitor, UI and debounced JSON writer share this collection.
    public ConcurrentDictionary<string, ControllerDeadzoneSettings> Controllers { get; set; } = new(StringComparer.OrdinalIgnoreCase);
}
