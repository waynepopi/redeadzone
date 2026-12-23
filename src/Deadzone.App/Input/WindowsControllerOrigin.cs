using System.Runtime.InteropServices;

namespace Deadzone.App.Input;

/// <summary>Reject our Xbox Series BT output without blacklisting physical Xbox VID/PIDs.</summary>
internal static unsafe class WindowsControllerOrigin
{
    internal enum Origin { Unknown, Physical, Virtual }

    // DEVPKEY_Device_InstanceId from devpkey.h. Resolve the device interface through
    // Windows instead of trying to parse an opaque SDL device path into a devnode.
    [StructLayout(LayoutKind.Sequential)]
    private struct PropertyKey { public Guid Category; public uint Number; }
    private static readonly PropertyKey InstanceIdKey = new()
    {
        Category = new Guid("78C34FC8-104A-4ACA-9EA4-524D52996E57"), Number = 256
    };

    public static Origin Identify(string? path)
    {
        if (string.IsNullOrWhiteSpace(path)) return Origin.Unknown;
        if (IsMaestro(path)) return Origin.Virtual;
        if (!OperatingSystem.IsWindows() || !path.StartsWith(@"\\?\", StringComparison.Ordinal))
            return Origin.Unknown;

        const int capacity = 512;
        char* buffer = stackalloc char[capacity];
        uint bytes = capacity * sizeof(char);
        if (CM_Get_Device_Interface_PropertyW(path, in InstanceIdKey, out uint type, buffer, ref bytes, 0) != 0 ||
            type != 18 || bytes < 4 || bytes > capacity * sizeof(char)) return Origin.Unknown;

        if (CM_Locate_DevNodeW(out var node, buffer, 0) != 0) return Origin.Unknown;
        bool physical = false;
        for (int depth = 0; depth < 8; depth++)
        {
            if (CM_Get_Device_IDW(node, buffer, capacity, 0) != 0) break;
            string id = new(buffer);
            if (IsMaestro(id)) return Origin.Virtual;
            if (id.StartsWith(@"USB\", StringComparison.OrdinalIgnoreCase) ||
                id.StartsWith(@"BTHENUM\", StringComparison.OrdinalIgnoreCase) ||
                id.StartsWith(@"BTHLEDEVICE\", StringComparison.OrdinalIgnoreCase) ||
                id.StartsWith(@"BTHLE\", StringComparison.OrdinalIgnoreCase))
                physical = true;
            if (CM_Get_Parent(out var parent, node, 0) != 0) break;
            node = parent;
        }
        return physical ? Origin.Physical : Origin.Unknown;
    }

    // Some SDL backends report only an XInput slot. When admitting a new opaque
    // device, wait for Windows to finish removing any residual virtual outputs.
    public static bool CanAdmitOpaqueDevices()
    {
        if (!OperatingSystem.IsWindows()) return true;
        const uint flags = 0x00000001 | 0x00000100; // ENUMERATOR | PRESENT
        if (CM_Get_Device_ID_List_SizeW(out uint count, "SWD", flags) != 0 || count == 0)
            return false;

        char[] ids = new char[count];
        fixed (char* p = ids)
        {
            if (CM_Get_Device_ID_ListW("SWD", p, count, flags) != 0) return false;
        }
        return !ids.AsSpan().Contains(@"SWD\HIDMAESTRO", StringComparison.OrdinalIgnoreCase);
    }

    private static bool IsMaestro(string value) =>
        value.Contains("HIDMAESTRO", StringComparison.OrdinalIgnoreCase);

    [DllImport("cfgmgr32.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
    private static extern uint CM_Get_Device_Interface_PropertyW(string path, in PropertyKey key, out uint type,
        char* buffer, ref uint bytes, uint flags);

    [DllImport("cfgmgr32.dll", ExactSpelling = true)]
    private static extern uint CM_Locate_DevNodeW(out uint node, char* id, uint flags);

    [DllImport("cfgmgr32.dll", ExactSpelling = true)]
    private static extern uint CM_Get_Device_IDW(uint node, char* id, uint length, uint flags);

    [DllImport("cfgmgr32.dll", ExactSpelling = true)]
    private static extern uint CM_Get_Parent(out uint parent, uint child, uint flags);

    [DllImport("cfgmgr32.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
    private static extern uint CM_Get_Device_ID_List_SizeW(out uint count, string filter, uint flags);

    [DllImport("cfgmgr32.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
    private static extern uint CM_Get_Device_ID_ListW(string filter, char* ids, uint length, uint flags);
}
