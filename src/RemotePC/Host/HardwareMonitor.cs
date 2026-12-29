using System.Runtime.InteropServices;
using Microsoft.Win32;

namespace RemotePC.Host;

public sealed record HardwareSnapshot(
    string CpuName, double? CpuPercent, double? CpuTempC,
    string GpuName, double? GpuPercent, double? GpuTempC, double? EncoderPercent,
    double? VramUsedGb, double? VramTotalGb, double? MemoryUsedGb, double? MemoryTotalGb,
    string TemperatureSource);

/// <summary>One sampler per host. Concurrent requests share the same sample for one second.</summary>
public sealed class HardwareMonitor : IDisposable
{
    internal const double GiB = 1L << 30;
    private readonly object _gate = new();
    private readonly CpuThermometer _thermometer = new();
    private readonly string _cpu = ReadCpuName();
    private readonly GpuReader _gpu = new();
    private (ulong Idle, ulong Total)? _previous = CpuTimes();
    private HardwareSnapshot? _last;
    private long _lastAt;
    private bool _disposed;

    public Task<HardwareSnapshot> ReadAsync(CancellationToken ct) => Task.Run(() =>
    {
        lock (_gate)
        {
            ct.ThrowIfCancellationRequested();
            ObjectDisposedException.ThrowIf(_disposed, this);
            if (_last != null && Environment.TickCount64 - _lastAt < 1000) return _last;

            var gpu = _gpu.Read();
            var (temperature, source) = _thermometer.Read();
            var sources = string.Join(" · ", new[] { source, gpu.TemperatureSource }.Where(s => s != null));
            var memory = new MemoryStatus { Size = (uint)Marshal.SizeOf<MemoryStatus>() };
            var hasMemory = GlobalMemoryStatusEx(ref memory);
            var cpu = CpuTimes();
            double? cpuPercent = null;
            if (_previous is { } prev && cpu is { } now && now.Total > prev.Total && now.Idle >= prev.Idle)
                cpuPercent = Math.Clamp(100 - 100d * (now.Idle - prev.Idle) / (now.Total - prev.Total), 0, 100);
            _previous = cpu;

            _lastAt = Environment.TickCount64;
            return _last = new HardwareSnapshot(_cpu, cpuPercent, temperature,
                gpu.Name, gpu.Load, gpu.Temperature, gpu.Encoder, gpu.Used, gpu.Total,
                hasMemory ? (memory.Total - memory.Available) / GiB : null,
                hasMemory ? memory.Total / GiB : null, sources);
        }
    }, ct);

    private static string ReadCpuName()
    {
        try
        {
            var name = Registry.GetValue(@"HKEY_LOCAL_MACHINE\HARDWARE\DESCRIPTION\System\CentralProcessor\0",
                "ProcessorNameString", null) as string;
            if (!string.IsNullOrWhiteSpace(name)) return name.Trim();
        }
        catch (UnauthorizedAccessException) { }
        return $"{Environment.ProcessorCount} 逻辑处理器";
    }

    // Windows kernel time already includes idle time.
    private static (ulong Idle, ulong Total)? CpuTimes() =>
        GetSystemTimes(out var idle, out var kernel, out var user) ? (idle, kernel + user) : null;

    public void Dispose()
    {
        lock (_gate)
        {
            if (_disposed) return;
            _disposed = true;
            _gpu.Dispose();
        }
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct MemoryStatus
    {
        public uint Size, Load;
        public ulong Total, Available, PageTotal, PageAvailable, VirtualTotal, VirtualAvailable, Extended;
    }

    [DllImport("kernel32.dll")] private static extern bool GetSystemTimes(out ulong idle, out ulong kernel, out ulong user);
    [DllImport("kernel32.dll")] private static extern bool GlobalMemoryStatusEx(ref MemoryStatus status);
}
