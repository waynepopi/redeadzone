using Deadzone.App.Input;
using Deadzone.App.Settings;
using Deadzone.Core.Models;

namespace Deadzone.App.Services;

/// <summary>
/// A connection survives a rescan by its SDL instance ID. A saved profile can
/// cross connections only by an exact identity or a deliberate button press.
/// </summary>
internal sealed class ControllerProfiles(AppSettings settings, SettingsService store)
{
    private static readonly StringComparer Keys = StringComparer.OrdinalIgnoreCase;
    private bool _changed;

    public ControllerSession[] Match(ControllerDescriptor[] devices, ControllerSession[] previous,
        ControllerSession? choice = null, ControllerDescriptor? pressed = null)
    {
        var next = new List<ControllerSession>();
        foreach (var group in devices.GroupBy(d => d.Key, Keys))
        {
            var first = group.First();
            var remaining = new List<ControllerDescriptor>();
            foreach (var device in group)
            {
                var live = previous.FirstOrDefault(s => s.IsConnected &&
                    s.Descriptor!.InstanceId == device.InstanceId && Keys.Equals(s.Descriptor.Key, device.Key));
                if (live != null) next.Add(live);
                else if (device == pressed && choice != null)
                    next.Add(Create(choice.ProfileKey, device, device));
                else remaining.Add(device);
            }

            string key = first.Key;
            string model = first.ModelKey ?? key;
            bool anonymous = Keys.Equals(key, model) && !first.IsReliableIdentity;
            settings.PairingProfiles.TryGetValue(key, out var saved);
            // Older builds sometimes saved an ephemeral SDL ID for duplicate
            // names. Expose those settings as choices, never as proof of identity.
            var legacy = saved == null && anonymous ? LegacyProfiles(model) : [];
            // Even a single pad without a serial could be its identical twin
            // returning alone. A live instance needs no further confirmation.
            bool returning = anonymous && remaining.Count > 0 &&
                             (settings.OutputSlots.ContainsKey(key) || settings.Controllers.ContainsKey(key));
            bool ambiguous = returning || saved != null || group.Count() > 1 || legacy.Length > 0 ||
                             (!first.IsReliableIdentity && !anonymous);
            if (!ambiguous)
            {
                if (remaining.Count > 0)
                {
                    // Upgrade a lone v2.1 model profile once, when no other pad
                    // of the model is present or has previously used a slot.
                    if (!Keys.Equals(key, model) && settings.Controllers.TryGetValue(model, out var old) &&
                        !settings.OutputSlots.ContainsKey(model) && !settings.Controllers.ContainsKey(key) &&
                        devices.Count(d => Keys.Equals(d.ModelKey, model)) == 1 &&
                        !settings.OutputSlots.Keys.Any(k => k.StartsWith(model + "#serial:", StringComparison.OrdinalIgnoreCase)))
                    {
                        settings.Controllers[key] = old;
                        _changed = true;
                    }
                    next.Add(Create(key, first, first));
                }
                continue;
            }

            // Remember a collision even when only one device is present on
            // the next launch. Keep an already assigned pad in service.
            var profiles = new List<string>(saved ?? legacy);
            if (profiles.Count == 0 || (saved == null && settings.Controllers.ContainsKey(key) && !profiles.Contains(key, Keys)))
                profiles.Insert(0, key);
            for (int suffix = 2; profiles.Count < group.Count(); ++suffix)
            {
                string local = $"{key}#local:{suffix}";
                if (!profiles.Contains(local, Keys)) profiles.Add(local);
            }
            if (saved == null || !profiles.SequenceEqual(saved, Keys))
            {
                settings.PairingProfiles[key] = profiles.ToArray();
                _changed = true;
            }

            if (remaining.Count == 0) continue;
            foreach (string profile in profiles)
            {
                if (next.Any(s => Keys.Equals(s.ProfileKey, profile))) continue;
                var pending = previous.FirstOrDefault(s => s.NeedsConfirmation && Keys.Equals(s.ProfileKey, profile));
                next.Add(pending ?? Create(profile, first, null));
            }
        }
        if (_changed)
        {
            store.RequestSave(settings);
            _changed = false;
        }
        return next.OrderBy(s => s.Slot).ToArray();
    }

    private string[] LegacyProfiles(string model)
    {
        string prefix = model + "#id";
        return settings.Controllers.Keys.Where(k =>
            k.StartsWith(prefix, StringComparison.OrdinalIgnoreCase) &&
            uint.TryParse(k.AsSpan(prefix.Length), out _)).Order(Keys).ToArray();
    }

    private ControllerSession Create(string profile, ControllerDescriptor source, ControllerDescriptor? live)
    {
        if (!settings.OutputSlots.TryGetValue(profile, out int slot))
        {
            var used = settings.OutputSlots.Values.ToHashSet();
            slot = 0;
            while (used.Contains(slot)) ++slot;
            settings.OutputSlots[profile] = slot;
            _changed = true;
        }
        var tuning = settings.Controllers.TryGetValue(profile, out var saved)
            ? saved.ToSettings() : DeadzoneSettings.Default;
        return new ControllerSession(profile, source.Key, slot, source.DisplayName, tuning, live);
    }
}
