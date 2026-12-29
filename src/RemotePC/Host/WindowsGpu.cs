using System.Management;
using System.Runtime.InteropServices;
using Microsoft.Win32;

namespace RemotePC.Host;

/// <summary>Vendor-neutral WDDM fallback. Match counters to one physical adapter by its current LUID.</summary>
internal sealed class WindowsGpu : IDisposable
{
    private string _name = "GPU";
    private string _instance = "";
    private long _luid;
    private double? _total;
    private nint _query, _engines, _memory;

    public WindowsGpu()
    {
        try
        {
            using var dx = Registry.LocalMachine.OpenSubKey(@"SOFTWARE\Microsoft\DirectX");
            // A disabled or previously installed adapter has no active LUID.
            long best = -1;
            foreach (var key in dx?.GetSubKeyNames() ?? [])
            {
                using var info = dx!.OpenSubKey(key);
                if (info?.GetValue("AdapterLuid") is not long luid || luid == 0
                    || info.GetValue("Description") is not string name
                    || name.StartsWith("Microsoft ", StringComparison.OrdinalIgnoreCase)) continue;
                var size = info.GetValue("DedicatedVideoMemory") as long? ?? 0;
                if (size <= best) continue;
                _luid = luid;
                _name = name;
                best = size;
                _total = size > 0 ? size / HardwareMonitor.GiB : null;
            }
            if (_luid == 0)
            {
                using var query = new ManagementObjectSearcher("SELECT Name FROM Win32_VideoController");
                using var cards = query.Get();
                foreach (var card in cards)
                    using (card)
                        if (card["Name"] is string name) { _name = name; break; }
                return;
            }
            _instance = $"luid_0x{(uint)(_luid >> 32):x8}_0x{(uint)_luid:x8}_phys_0";
            if (PdhOpenQueryW(null, 0, out _query) != 0) return;
            PdhAddEnglishCounterW(_query, @"\GPU Engine(*)\Utilization Percentage", 0, out _engines);
            PdhAddEnglishCounterW(_query, @"\GPU Adapter Memory(*)\Dedicated Usage", 0, out _memory);
        }
        catch (Exception e) when (e is UnauthorizedAccessException or ManagementException or COMException
            or System.Security.SecurityException or EntryPointNotFoundException or DllNotFoundException)
        {
            Dispose();
        }
    }

    public GpuSample Read()
    {
        double? load = null, encode = null, used = null;
        if (_query != 0 && PdhCollectQueryData(_query) == 0)
        {
            // Counters are per process and engine. Sum across processes for each
            // engine, then take the busiest engine instead of adding unrelated loads.
            var totals = new Dictionary<string, double>(StringComparer.OrdinalIgnoreCase);
            foreach (var (key, value) in Values(_engines))
            {
                var i = key.IndexOf(_instance, StringComparison.OrdinalIgnoreCase);
                if (i == -1) continue;
                var engine = key[(i + _instance.Length)..];
                totals[engine] = totals.GetValueOrDefault(engine) + value;
            }
            foreach (var (engine, value) in totals)
            {
                var percent = Math.Clamp(value, 0, 100);
                load = Math.Max(load ?? 0, percent);
                if (engine.Contains("VideoEncode", StringComparison.OrdinalIgnoreCase))
                    encode = Math.Max(encode ?? 0, percent);
            }
            foreach (var (key, value) in Values(_memory))
                if (key.Equals(_instance, StringComparison.OrdinalIgnoreCase)) used = value / HardwareMonitor.GiB;
        }
        var temp = ReadTemperature();
        return new GpuSample(_name, load, temp, encode, used, _total, temp == null ? null : "WDDM");
    }

    private static IEnumerable<(string Key, double Value)> Values(nint counter)
    {
        const uint formatDouble = 0x200, moreData = 0x800007D2;
        uint bytes = 0;
        if (counter == 0 || PdhGetFormattedCounterArrayW(counter, formatDouble, ref bytes, out _, 0) != moreData
            || bytes > 16 * 1024 * 1024) yield break;
        var buffer = Marshal.AllocHGlobal((int)bytes);
        try
        {
            if (PdhGetFormattedCounterArrayW(counter, formatDouble, ref bytes, out var count, buffer) != 0) yield break;
            var stride = Marshal.SizeOf<CounterItem>();
            for (var i = 0; i < count; i++)
            {
                var item = Marshal.PtrToStructure<CounterItem>(buffer + i * stride);
                if (item.Status <= 1 && double.IsFinite(item.Value)
                    && Marshal.PtrToStringUni(item.Name) is { } key) yield return (key, item.Value);
            }
        }
        finally { Marshal.FreeHGlobal(buffer); }
    }

    private double? ReadTemperature()
    {
        var adapter = new Adapter { Luid = _luid };
        if (_luid == 0 || D3DKMTOpenAdapterFromLuid(ref adapter) != 0) return null;
        try
        {
            // D3DKMT_ADAPTER_PERFDATA, WDDM 2.4+. PhysicalAdapterIndex = 0.
            var data = new byte[64];
            var pinned = GCHandle.Alloc(data, GCHandleType.Pinned);
            try
            {
                var request = new AdapterRequest
                {
                    Adapter = adapter.Handle, Type = 62, Data = pinned.AddrOfPinnedObject(), Bytes = (uint)data.Length
                };
                if (D3DKMTQueryAdapterInfo(ref request) != 0) return null;
                var tenths = BitConverter.ToUInt32(data, 56);
                return tenths is > 0 and < 1500 ? tenths / 10d : null;
            }
            finally { pinned.Free(); }
        }
        finally { D3DKMTCloseAdapter(ref adapter.Handle); }
    }

    public void Dispose()
    {
        if (_query != 0) PdhCloseQuery(_query);
        _query = 0;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct CounterItem { public nint Name; public uint Status; public double Value; }
    [StructLayout(LayoutKind.Sequential)]
    private struct Adapter { public long Luid; public uint Handle; }
    [StructLayout(LayoutKind.Sequential)]
    private struct AdapterRequest { public uint Adapter, Type; public nint Data; public uint Bytes; }

    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [DllImport("pdh.dll", CharSet = CharSet.Unicode)] private static extern uint PdhOpenQueryW(string? source, nint data, out nint query);
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [DllImport("pdh.dll", CharSet = CharSet.Unicode)] private static extern uint PdhAddEnglishCounterW(nint query, string path, nint data, out nint counter);
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [DllImport("pdh.dll")] private static extern uint PdhCollectQueryData(nint query);
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [DllImport("pdh.dll")] private static extern uint PdhGetFormattedCounterArrayW(nint counter, uint format, ref uint bytes, out uint count, nint buffer);
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [DllImport("pdh.dll")] private static extern uint PdhCloseQuery(nint query);
    [DllImport("gdi32.dll")] private static extern int D3DKMTOpenAdapterFromLuid(ref Adapter adapter);
    [DllImport("gdi32.dll")] private static extern int D3DKMTQueryAdapterInfo(ref AdapterRequest request);
    [DllImport("gdi32.dll")] private static extern int D3DKMTCloseAdapter(ref uint handle);
}
