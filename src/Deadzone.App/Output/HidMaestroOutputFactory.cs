using HIDMaestro;

namespace Deadzone.App.Output;

/// <summary>
/// Owns the shared driver context for this app. Reserving a slot during
/// discovery does not create a device or touch the driver.
/// </summary>
public sealed class HidMaestroOutputFactory : IDisposable
{
    internal const string ProfileId = "xbox-series-xs-bt";

    private readonly object _sync = new();
    private readonly Dictionary<int, HidMaestroVirtualController> _slots = new();
    private HMContext? _context;
    private HMProfile? _profile;
    private bool _disposed;

    public IVirtualController Create(int slot)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(slot);
        lock (_sync)
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            if (_slots.ContainsKey(slot))
                throw new InvalidOperationException($"Output slot {slot + 1} is already assigned.");

            var output = new HidMaestroVirtualController(this, slot);
            _slots.Add(slot, output);
            return output;
        }
    }

    internal HMProfile Initialize()
    {
        lock (_sync)
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            if (_profile != null) return _profile;

            var context = new HMContext();
            try
            {
                if (context.LoadDefaultProfiles() <= 0)
                    throw new InvalidOperationException("HIDMaestro failed to load default profiles.");
                var profile = context.GetProfile(ProfileId);
                if (profile == null || !profile.IsDeployable ||
                    profile.Sticks.Count < 2 || profile.Triggers.Count < 2)
                    throw new InvalidOperationException($"HIDMaestro profile '{ProfileId}' is unavailable or incomplete.");

                context.InstallDriver();
                _context = context;
                _profile = profile;
                return profile;
            }
            catch
            {
                context.Dispose();
                throw;
            }
        }
    }

    internal HMController Connect(int slot)
    {
        lock (_sync)
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            if (_context == null || _profile == null)
                throw new InvalidOperationException("Virtual output is not initialized.");

            // Preserve the original player's durable key. Additional outputs
            // have their own identity regardless of the order they start.
            return _context.CreateController(_profile, $"deadzone-slot{slot}");
        }
    }

    internal void Release(int slot)
    {
        lock (_sync) _slots.Remove(slot);
    }

    public void Dispose()
    {
        HidMaestroVirtualController[] remaining;
        lock (_sync)
        {
            if (_disposed) return;
            _disposed = true;
            remaining = _slots.Values.ToArray();
            _slots.Clear();
        }

        // Never enter an output's lock while holding the factory lock.
        foreach (var output in remaining)
        {
            try { output.Dispose(); }
            catch { /* Let context disposal finish any incomplete teardown. */ }
        }
        _context?.Dispose();
    }
}
