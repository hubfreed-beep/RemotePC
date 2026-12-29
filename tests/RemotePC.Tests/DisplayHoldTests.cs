using RemotePC.Host;

// No Windows display APIs, networking, sleeps, or wall-clock dependencies.
internal static class DisplayHoldTests
{
    static readonly DisplayMode Native = new(3840, 2160, 144, "panel-A");
    static readonly DisplayMode FullHd = new(1920, 1080, 144, "panel-A");
    static readonly DisplayMode Qhd = new(2560, 1440, 144, "panel-A");
    static readonly Guid Session = Guid.Parse("11111111-1111-1111-1111-111111111111");
    static readonly Guid Another = Guid.Parse("22222222-2222-2222-2222-222222222222");
    const string Target = "1920x1080";

    internal sealed class Rig : IPreviewDisplay
    {
        long _now;
        internal readonly DisplayHold Hold;
        internal DisplayMode Current = Native;
        internal DisplayMode? Registry;
        internal readonly List<DisplayMode> Writes = [];
        internal bool Rdp, Unsupported;
        internal Rig() => Hold = new DisplayHold(this, () => _now);
        public DisplayMode Read() => Rdp ? throw new InvalidOperationException("RDP") : Current;
        public DisplayMode? Saved() => Registry;
        public void Set(DisplayMode mode)
        {
            if (Unsupported) throw new InvalidOperationException("Unsupported");
            Writes.Add(mode);
            Current = mode;
        }
        internal void Advance(int ms, bool tick = true)
        {
            _now += ms;
            if (tick) Hold.Tick();
        }
        internal void Request(string mode = Target, int status = 204, string client = "client-A", Guid? session = null)
        {
            var result = Hold.Request(client, session ?? Session, mode);
            Check(result.Status == status, $"{mode} returned {result.Status}, expected {status}");
            Check(status == 204 || !string.IsNullOrWhiteSpace(result.Message), "Missing failure explanation");
        }
        internal void ExpectWrites(params DisplayMode[] expected) =>
            Check(Writes.SequenceEqual(expected), $"Unexpected sequence of {Writes.Count} display writes");
    }

    static void Check(bool condition, string detail)
    {
        if (!condition) throw new InvalidOperationException("DisplayHold: " + detail);
    }

    internal static void Run()
    {
        ValidateRequests();
        RestoreAndRenew();
        ExclusiveOwner();
        SunshineRevertAndLateJoin();
        DeviceChanges();
        SessionChangesAndShutdown();
        Console.WriteLine("PASS  Display hold, owner isolation, renewal, timeout, Sunshine handoff, RDP and 4K restore");
    }

    static void ValidateRequests()
    {
        var rig = new Rig();
        foreach (var invalid in new[] { "", "0x0", "638x360", "640x358", "8194x4320", "3840x8194",
            "1921x1080", "1920x1079", "0192x1080", "1920x0720", "1920X1080", "1920×1080",
            "1920 x 1080", "+640x480", "1920x1080\n", "1920x1080x60", "Release" })
            rig.Request(invalid, 422);
        rig.Request(status: 422, client: "");
        rig.Request(status: 422, session: Guid.Empty);
        Check(!rig.Hold.Active && rig.Current == Native, "Invalid request acquired a display");
        rig.Unsupported = true;
        rig.Request(status: 503);
        Check(!rig.Hold.Active, "Failed mode set kept ownership");
        rig.ExpectWrites();
        rig.Unsupported = false;
        rig.Request("640x360");
        rig.Request("release");
        Check(rig.Current == Native, "Could not recover after failed mode set");
    }

    static void RestoreAndRenew()
    {
        var rig = new Rig();
        rig.Request();
        Check(rig.Hold.Active && rig.Current == FullHd, "Initial hold did not apply");
        rig.Advance(DisplayHold.TimeoutMs - 1);
        rig.Request();
        rig.Advance(DisplayHold.TimeoutMs - 1);
        Check(rig.Hold.Active && rig.Current == FullHd, "Renewal expired prematurely");
        rig.ExpectWrites(FullHd);
        rig.Advance(1);
        Check(!rig.Hold.Active && rig.Current == Native, "Expired hold did not restore 4K/144 Hz");
        rig.Request("release");
        rig.ExpectWrites(FullHd, Native);

        rig.Request();
        rig.Request("2560x1440");
        rig.Request("release");
        rig.Request("release");
        rig.ExpectWrites(FullHd, Native, FullHd, Qhd, Native);
    }

    static void ExclusiveOwner()
    {
        var rig = new Rig();
        rig.Request();
        rig.Advance(DisplayHold.TimeoutMs - 1);
        foreach (var command in new[] { "2560x1440", "release" })
        {
            rig.Request(command, 409, client: "client-B");
            rig.Request(command, 409, session: Another);
        }
        Check(rig.Hold.Active && rig.Current == FullHd, "Conflicting client displaced owner");
        rig.ExpectWrites(FullHd);
        // Expiration must be checked on requests, even if the periodic timer hasn't run yet.
        rig.Advance(1, tick: false);
        rig.Request("2560x1440", client: "client-B", session: Another);
        rig.Request("release", 409);
        rig.Request("release", client: "client-B", session: Another);
        rig.ExpectWrites(FullHd, Native, Qhd, Native);
    }

    static void SunshineRevertAndLateJoin()
    {
        var rig = new Rig();
        rig.Request();
        rig.Advance(3000);
        rig.Current = Native; // Sunshine's delayed disconnect restoration.
        rig.Request();
        rig.Request("release");
        rig.ExpectWrites(FullHd, FullHd, Native);

        var joined = new Rig { Current = FullHd, Registry = Native };
        joined.Request();
        joined.Request();
        joined.ExpectWrites();
        joined.Request("release");
        joined.ExpectWrites(Native);

        var unknown = new Rig { Current = FullHd };
        unknown.Request();
        unknown.Advance(3000);
        unknown.Current = Native;
        unknown.Request();
        unknown.Request("release");
        unknown.ExpectWrites(FullHd, Native);

        var unchanged = new Rig { Current = FullHd, Registry = Native with { Device = "panel-B" } };
        unchanged.Request();
        unchanged.Request("release");
        unchanged.ExpectWrites();
    }

    static void DeviceChanges()
    {
        var rig = new Rig();
        rig.Request();
        rig.Current = FullHd with { Device = "panel-B" };
        rig.Request("2560x1440", 409);
        rig.Request("release", 503);
        rig.Advance(1000);
        rig.ExpectWrites(FullHd);
        rig.Current = FullHd;
        rig.Advance(1000);
        rig.ExpectWrites(FullHd, Native);

        var manual = new Rig();
        manual.Request();
        manual.Current = Qhd;
        manual.Request("release");
        manual.ExpectWrites(FullHd);
        Check(manual.Current == Qhd && !manual.Hold.Active, "Unrelated manual change was reverted");
    }

    static void SessionChangesAndShutdown()
    {
        var rig = new Rig { Rdp = true };
        rig.Request(status: 503);
        Check(!rig.Hold.Active, "RDP desktop acquired a hold");
        rig.Rdp = false;
        rig.Request();
        rig.Rdp = true;
        rig.Request("release", 503);
        rig.Advance(5000);
        rig.ExpectWrites(FullHd);
        rig.Rdp = false;
        rig.Advance(1000);
        rig.ExpectWrites(FullHd, Native);

        rig.Request();
        Check(rig.Hold.Stop().Status == 204 && !rig.Hold.Active, "Service stop failed");
        rig.Request(status: 503);
        rig.Advance(DisplayHold.TimeoutMs);
        Check(rig.Hold.Stop().Status == 204, "Repeated stop failed");
        rig.ExpectWrites(FullHd, Native, FullHd, Native);
    }
}
