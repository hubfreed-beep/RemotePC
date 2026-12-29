using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;

namespace RemotePC.Host;

internal readonly record struct DisplayMode(int Width, int Height, int Hz, string Device);

internal interface IPreviewDisplay
{
    DisplayMode Read();
    DisplayMode? Saved();
    void Set(DisplayMode mode);
}

/// <summary>Temporary mode changes on the active console's primary display only.</summary>
internal sealed class WindowsDisplay : IPreviewDisplay
{
    const int CurrentSettings = -1, RegistrySettings = -2;
    const uint Attached = 1, Primary = 4, MirroringDriver = 8, Remote = 0x04000000;
    const uint MonitorInterface = 1, Interlaced = 2, CdsTest = 2;
    const uint DmWidth = 0x80000, DmHeight = 0x100000, DmFlags = 0x200000, DmFrequency = 0x400000;
    const string NoDisplay = "找不到活动主屏。请确认已连接显示器或显示模拟器，并登录主机。";
    const string Changed = "主屏或显示布局已变更。为保护当前设置，请重新开启预览。";

    sealed record Desktop(string Name, DisplayMode Mode, List<(int X, int Y, int Width, int Height)> Others);

    public DisplayMode Read() => Inspect().Mode;

    public DisplayMode? Saved()
    {
        var desktop = Inspect();
        if (!ReadMode(desktop.Name, RegistrySettings, out var saved)) return null;
        return new DisplayMode(saved.Width, saved.Height, saved.Hz, desktop.Mode.Device);
    }

    public void Set(DisplayMode mode)
    {
        var desktop = Inspect();
        var current = desktop.Mode;
        if (mode.Device != current.Device) throw new InvalidOperationException(Changed);
        if (mode.Width <= 0 || mode.Height <= 0)
            throw new InvalidOperationException("请指定有效的主屏分辨率。");
        int preferred = mode.Hz > 1 ? mode.Hz : current.Hz;
        if (mode.Width == current.Width && mode.Height == current.Height && preferred == current.Hz) return;
        if (!PreservesLayout(current, mode, desktop.Others))
            throw new InvalidOperationException("切换到该分辨率会影响扩展屏布局。请保留当前主屏分辨率。");

        // Use only progressive modes exposed by this display's driver. No raw or custom timing.
        var supported = new Dictionary<int, DevMode>();
        for (int index = 0; ReadMode(desktop.Name, index, out var candidate); index++)
        {
            if (candidate.Width == mode.Width && candidate.Height == mode.Height &&
                candidate.Bpp == 32 && (candidate.Flags & Interlaced) == 0)
                supported.TryAdd(candidate.Hz, candidate);
        }
        foreach (var hz in Rates(preferred, supported.Keys))
        {
            var target = supported[hz];
            // Never supply DM_POSITION, CDS_SET_PRIMARY or CDS_UPDATEREGISTRY.
            target.Fields = DmWidth | DmHeight | DmFrequency | DmFlags;
            target.Extra = 0;
            var probe = target;
            int test = ChangeDisplaySettingsExW(desktop.Name, ref probe, 0, CdsTest, 0);
            if (test == -2) continue; // DISP_CHANGE_BADMODE: try a supported rate near 60 Hz.
            if (test != 0) throw Failure(test);

            var latest = Inspect();
            if (latest.Mode != current || !latest.Others.SequenceEqual(desktop.Others))
                throw new InvalidOperationException(Changed);
            int result = ChangeDisplaySettingsExW(desktop.Name, ref target, 0, 0, 0);
            if (result != 0) throw Failure(result);
            return;
        }
        throw new InvalidOperationException($"主屏没有可安全切换的 {mode.Width} × {mode.Height} 模式。请从主机支持的分辨率中选择。");
    }

    internal static IEnumerable<int> Rates(int preferred, IEnumerable<int> supported) =>
        supported.Where(hz => hz > 1 && (hz == preferred || hz is >= 50 and <= 75))
            .Distinct().OrderBy(hz => hz == preferred ? -1 : Math.Abs(hz - 60)).ThenBy(hz => hz);

    // The primary screen stays at (0,0). Windows may otherwise move an adjacent
    // output automatically to close a gap or remove an overlap.
    internal static bool PreservesLayout(DisplayMode before, DisplayMode after,
        IEnumerable<(int X, int Y, int Width, int Height)> others)
    {
        foreach (var (x, y, width, height) in others)
        {
            long right = (long)x + width, bottom = (long)y + height;
            bool Overlaps(DisplayMode p) => x < p.Width && right > 0 && y < p.Height && bottom > 0;
            bool Touches(DisplayMode p) =>
                ((x == p.Width || right == 0) && y < p.Height && bottom > 0) ||
                ((y == p.Height || bottom == 0) && x < p.Width && right > 0);
            if (width <= 0 || height <= 0 || Overlaps(before) || Overlaps(after) || Touches(before) != Touches(after))
                return false;
        }
        return true;
    }

    static Desktop Inspect()
    {
        if (SunshineManager.IsRemoteSession())
            throw new InvalidOperationException("当前是 Windows 远程桌面会话。请先断开 RDP，在主机控制台登录后再调整主屏。");
        var others = new List<(int, int, int, int)>();
        Desktop? desktop = null;
        for (uint i = 0; GetDevice(null, i, out var adapter); i++)
        {
            if ((adapter.Flags & Attached) == 0 || (adapter.Flags & MirroringDriver) != 0) continue;
            var name = adapter.Name;
            if ((adapter.Flags & Remote) != 0 || string.IsNullOrEmpty(name) ||
                !ReadMode(name, CurrentSettings, out var active))
                throw new InvalidOperationException(NoDisplay);
            if ((adapter.Flags & Primary) == 0)
            {
                others.Add((active.X, active.Y, active.Width, active.Height));
                continue;
            }
            if (desktop != null || active.X != 0 || active.Y != 0) throw new InvalidOperationException(Changed);

            // The GDI name (e.g. DISPLAY1) can be reused after a hot-plug. Bind
            // the saved mode to the current monitor interface and orientation too.
            string? monitorId = null;
            for (uint j = 0; GetDevice(name, j, out var monitor); j++)
            {
                if ((monitor.Flags & Attached) == 0) continue;
                if (monitorId != null)
                    throw new InvalidOperationException("主屏正在复制到多台显示器，无法单独切换主屏。");
                if (string.IsNullOrWhiteSpace(monitor.Id)) throw new InvalidOperationException(NoDisplay);
                monitorId = monitor.Id;
            }
            if (monitorId == null) throw new InvalidOperationException(NoDisplay);
            string identity = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(
                $"{name}|{monitorId}|{active.Orientation}")));
            desktop = new Desktop(name, new DisplayMode(active.Width, active.Height, active.Hz, identity), others);
        }
        return desktop ?? throw new InvalidOperationException(NoDisplay);
    }

    static InvalidOperationException Failure(int code) => new(code switch
    {
        1 => "该显示模式需要重启才能生效，无法用于临时预览。",
        -2 => "主屏不支持该显示模式，请尝试其他分辨率。",
        -6 => "该显示模式与当前多屏布局不兼容。",
        _ => $"Windows 无法切换主屏模式（错误 {code}）。请确认主机已解锁且显卡驱动可用。"
    });

    static bool ReadMode(string name, int index, out DevMode mode)
    {
        mode = new DevMode { Size = (ushort)Marshal.SizeOf<DevMode>() };
        return EnumDisplaySettingsW(name, index, ref mode) && mode.Width > 0 && mode.Height > 0;
    }

    static bool GetDevice(string? name, uint index, out DisplayDevice device)
    {
        device = new DisplayDevice { Size = (uint)Marshal.SizeOf<DisplayDevice>() };
        return EnumDisplayDevicesW(name, index, ref device, name == null ? 0u : MonitorInterface);
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    struct DisplayDevice
    {
        public uint Size;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)] public string? Name;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)] public string? Description;
        public uint Flags;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)] public string? Id;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)] public string? Key;
    }

    // DEVMODEW (wingdi.h). Preserve the full native structure for CDS_TEST and apply.
    [StructLayout(LayoutKind.Explicit, Size = 220)]
    struct DevMode
    {
        [FieldOffset(68)] public ushort Size;
        [FieldOffset(70)] public ushort Extra;
        [FieldOffset(72)] public uint Fields;
        [FieldOffset(76)] public int X;
        [FieldOffset(80)] public int Y;
        [FieldOffset(84)] public uint Orientation;
        [FieldOffset(168)] public int Bpp;
        [FieldOffset(172)] public int Width;
        [FieldOffset(176)] public int Height;
        [FieldOffset(180)] public uint Flags;
        [FieldOffset(184)] public int Hz;
    }

    [DllImport("user32.dll", ExactSpelling = true, CharSet = CharSet.Unicode)]
    static extern bool EnumDisplayDevicesW(string? name, uint index, ref DisplayDevice device, uint flags);
    [DllImport("user32.dll", ExactSpelling = true, CharSet = CharSet.Unicode)]
    static extern bool EnumDisplaySettingsW(string name, int index, ref DevMode mode);
    [DllImport("user32.dll", ExactSpelling = true, CharSet = CharSet.Unicode)]
    static extern int ChangeDisplaySettingsExW(string name, ref DevMode mode, nint window, uint flags, nint parameter);
}
