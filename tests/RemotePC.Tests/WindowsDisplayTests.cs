using RemotePC.Host;

internal static class WindowsDisplayTests
{
    // Synthetic timings and coordinates only. This test never queries or switches a display.
    internal static void Run()
    {
        static void Check(bool condition, string scenario)
        {
            if (!condition) throw new InvalidOperationException("Display selection failed for " + scenario);
        }

        Check(WindowsDisplay.Rates(160, [60, 160, 160, 59, 144, 75]).SequenceEqual([160, 60, 59, 75]),
            "retain original rate first");
        Check(WindowsDisplay.Rates(144, [50, 120, 59, 61, 59, 60]).SequenceEqual([60, 59, 61, 50]),
            "supported fallback closest to 60 Hz");
        Check(!WindowsDisplay.Rates(0, [0, 1, 30, 165]).Any(), "no safe timing");
        Check(WindowsDisplay.Rates(120, [120]).Single() == 120, "native high refresh");

        var large = new DisplayMode(3840, 2160, 160, "synthetic");
        var small = new DisplayMode(1920, 1080, 60, "synthetic");
        Check(WindowsDisplay.PreservesLayout(large, small, []), "single screen");
        Check(WindowsDisplay.PreservesLayout(large, small, [(-1920, 0, 1920, 1080), (0, -1080, 1920, 1080)]),
            "unchanged left and top neighbors");
        Check(!WindowsDisplay.PreservesLayout(large, small, [(3840, 0, 1920, 1080)]), "gap on right");
        Check(!WindowsDisplay.PreservesLayout(large, small, [(0, 2160, 1920, 1080)]), "gap below");
        Check(!WindowsDisplay.PreservesLayout(small, large, [(1920, 0, 1920, 1080)]), "overlap on right");
        Check(!WindowsDisplay.PreservesLayout(large, small, [(0, 0, 3840, 2160)]), "mirrored screen");
        Console.WriteLine("PASS  Synthetic primary display rates and multi-monitor layout checks");
    }
}
