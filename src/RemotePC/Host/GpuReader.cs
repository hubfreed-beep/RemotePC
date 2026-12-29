using System.Runtime.InteropServices;
using System.Text;

namespace RemotePC.Host;

internal readonly record struct GpuSample(string Name, double? Load, double? Temperature,
    double? Encoder, double? Used, double? Total, string? TemperatureSource);

/// <summary>Use the installed NVIDIA driver directly when available, without starting helper processes.</summary>
internal sealed class GpuReader : IDisposable
{
    private bool _ready;
    private nint _device;
    private string _name = "NVIDIA GPU";
    private long _retryAt;
    private WindowsGpu? _fallback;

    public GpuSample Read()
    {
        if (Environment.TickCount64 >= _retryAt)
        {
            try
            {
                if (!_ready) _ready = nvmlInit_v2() == 0;
                if (_ready && (_device != 0 || OpenDevice()))
                {
                    var hasMemory = nvmlDeviceGetMemoryInfo(_device, out var memory) == 0;
                    double? load = nvmlDeviceGetUtilizationRates(_device, out var rates) == 0 ? rates.Gpu : null;
                    double? temp = nvmlDeviceGetTemperature(_device, 0, out var degrees) == 0 ? degrees : null;
                    double? encoder = nvmlDeviceGetEncoderUtilization(_device, out var value, out _) == 0 ? value : null;
                    if (hasMemory || load != null || temp != null)
                    {
                        _fallback?.Dispose();
                        _fallback = null;
                        return new GpuSample(_name, load, temp, encoder,
                            hasMemory ? memory.Used / HardwareMonitor.GiB : null,
                            hasMemory ? memory.Total / HardwareMonitor.GiB : null,
                            temp == null ? null : "NVML");
                    }
                }
            }
            catch (Exception e) when (e is DllNotFoundException or EntryPointNotFoundException or BadImageFormatException)
            {
                _retryAt = long.MaxValue;
            }
            Shutdown();
            if (_retryAt != long.MaxValue) _retryAt = Environment.TickCount64 + 30_000;
        }
        return (_fallback ??= new WindowsGpu()).Read();
    }

    private bool OpenDevice()
    {
        if (nvmlDeviceGetHandleByIndex_v2(0, out _device) != 0) return false;
        var name = new StringBuilder(128);
        if (nvmlDeviceGetName(_device, name, (uint)name.Capacity) == 0) _name = name.ToString();
        return true;
    }

    private void Shutdown()
    {
        if (_ready) nvmlShutdown();
        _device = 0;
        _ready = false;
    }

    public void Dispose()
    {
        Shutdown();
        _fallback?.Dispose();
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct Memory { public ulong Total, Free, Used; }
    [StructLayout(LayoutKind.Sequential)]
    private struct Utilization { public uint Gpu, Memory; }

    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [DllImport("nvml.dll")] private static extern int nvmlInit_v2();
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [DllImport("nvml.dll")] private static extern int nvmlShutdown();
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [DllImport("nvml.dll")] private static extern int nvmlDeviceGetHandleByIndex_v2(uint index, out nint device);
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [DllImport("nvml.dll")] private static extern int nvmlDeviceGetName(nint device, StringBuilder name, uint length);
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [DllImport("nvml.dll")] private static extern int nvmlDeviceGetMemoryInfo(nint device, out Memory memory);
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [DllImport("nvml.dll")] private static extern int nvmlDeviceGetUtilizationRates(nint device, out Utilization rates);
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [DllImport("nvml.dll")] private static extern int nvmlDeviceGetTemperature(nint device, uint sensor, out uint celsius);
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [DllImport("nvml.dll")] private static extern int nvmlDeviceGetEncoderUtilization(nint device, out uint utilization, out uint periodUs);
}
