using System.IO;
using System.IO.MemoryMappedFiles;
using System.Management;
using System.Runtime.InteropServices;
using System.Text;

namespace RemotePC.Host;

/// <summary>Only consume already published sensors. An ACPI zone need not be the CPU.</summary>
internal sealed class CpuThermometer
{
    private long _nextProbe;
    private string? _provider;
    private Task<(double? Value, string? Source)>? _probe;

    public (double? Value, string? Source) Read()
    {
        // A missing WMI provider is common. Don't probe it every second or let a
        // stuck WMI service hold up the rest of the dashboard.
        if (_probe == null && Environment.TickCount64 < _nextProbe) return default;
        _probe ??= Task.Run(() => Probe(_provider));
        if (!_probe.Wait(120)) return default;
        var result = _probe.Result;
        _probe = null;
        _provider = result.Source;
        if (_provider == null) _nextProbe = Environment.TickCount64 + 30_000;
        return result;
    }

    private static (double?, string?) Probe(string? preferred)
    {
        foreach (var provider in new[] { "HWiNFO", "LibreHardwareMonitor", "OpenHardwareMonitor" }
                     .OrderByDescending(p => p == preferred))
        {
            try
            {
                var celsius = provider == "HWiNFO" ? FromSharedMemory() : FromWmi(provider);
                if (celsius is > 0 and < 150) return (celsius, provider);
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException or ManagementException
                or COMException or ArgumentException or InvalidOperationException or System.Security.SecurityException)
            {
                // The external monitor may be absent, inaccessible or stopping.
            }
        }
        return default;
    }

    private static int Priority(string name)
    {
        if (name.Contains("distance", StringComparison.OrdinalIgnoreCase)
            || name.Contains("limit", StringComparison.OrdinalIgnoreCase)) return 0;
        if (name.Contains("CPU Package", StringComparison.OrdinalIgnoreCase)
            || name.Contains("Tctl", StringComparison.OrdinalIgnoreCase)) return 4;
        if (name.Contains("Tdie", StringComparison.OrdinalIgnoreCase)
            || name.Contains("CPU Die", StringComparison.OrdinalIgnoreCase)) return 3;
        if (name.Contains("Core Max", StringComparison.OrdinalIgnoreCase)
            || name.Contains("Core Average", StringComparison.OrdinalIgnoreCase)) return 2;
        return name.StartsWith("CPU Core", StringComparison.OrdinalIgnoreCase)
            || name.StartsWith("Core #", StringComparison.OrdinalIgnoreCase) ? 1 : 0;
    }

    private static double? FromWmi(string provider)
    {
        using var query = new ManagementObjectSearcher(@"root\" + provider,
            "SELECT Identifier, Name, Value FROM Sensor WHERE SensorType='Temperature'");
        query.Options.Timeout = TimeSpan.FromSeconds(2);
        using var rows = query.Get();
        (int Rank, double? Temp) best = default;
        foreach (var row in rows)
        {
            using (row)
            {
                if (row["Identifier"] is not string id || !id.Contains("cpu/", StringComparison.OrdinalIgnoreCase)
                    || row["Value"] is not float value || value is not (> 0 and < 150)) continue;
                var rank = Priority(row["Name"] as string ?? "");
                if (rank > best.Rank || (rank > 0 && rank == best.Rank && value > best.Temp))
                    best = (rank, value);
            }
        }
        return best.Temp;
    }

    // The packed HWiNFO_SENSORS_SHARED_MEM2 header describes variable-length
    // sections. Use only the stable prefix of each reading and its original label.
    private static double? FromSharedMemory()
    {
        foreach (var scope in new[] { "Global", "Local" })
        {
            try
            {
                using var file = MemoryMappedFile.OpenExisting($@"{scope}\HWiNFO_SENS_SM2", MemoryMappedFileRights.Read);
                using var view = file.CreateViewAccessor(0, 0, MemoryMappedFileAccess.Read);
                if (ReadHwInfo(view) is { } temp) return temp;
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
        }
        return null;
    }

    private static double? ReadHwInfo(MemoryMappedViewAccessor view)
    {
        if (view.Capacity < 44 || view.ReadUInt32(0) != 0x48576953) return null;
        var age = DateTimeOffset.UtcNow.ToUnixTimeSeconds() - view.ReadInt64(12);
        if (age is < -10 or > 60) return null;
        long start = view.ReadUInt32(32), stride = view.ReadUInt32(36), count = view.ReadUInt32(40);
        if (start < 44 || stride < 292 || count > 16_384 || start + stride * count > view.Capacity) return null;
        var label = new byte[128];
        string TextAt(long address, int length)
        {
            view.ReadArray(address, label, 0, length);
            var end = Array.IndexOf(label, (byte)0, 0, length);
            return Encoding.ASCII.GetString(label, 0, end < 0 ? length : end);
        }
        (int Rank, double? Temp) best = default;
        for (long i = 0; i < count; i++)
        {
            var offset = start + i * stride;
            if (view.ReadUInt32(offset) != 1) continue; // SENSOR_READING_TYPE_TEMP
            var rank = Priority(TextAt(offset + 12, 128));
            if (rank == 0 || rank < best.Rank) continue;
            var unit = TextAt(offset + 268, 16);
            var value = view.ReadDouble(offset + 284);
            if (unit.EndsWith('F')) value = (value - 32) / 1.8;
            else if (!unit.EndsWith('C')) continue;
            if (value is > 0 and < 150 && (rank > best.Rank || value > best.Temp))
                best = (rank, value);
        }
        return best.Temp;
    }
}
