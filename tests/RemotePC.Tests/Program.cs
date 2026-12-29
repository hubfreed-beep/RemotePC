using System.Drawing.Imaging;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;
using RemotePC.Host;
using RemotePC.Preview;
using RemotePC.Streaming;

// Run from the repository root with dotnet run --project tests/RemotePC.Tests.
// Use an unlocked interactive desktop. Frames and one-use secrets never leave memory.
try
{
    if (args is ["--inspect-display"])
    {
        var driver=new WindowsDisplay();
        var active=driver.Read();
        var saved=driver.Saved();
        Check(active.Width>0 && active.Height>0 && active.Device.Length>0,"Missing primary display");
        Check(saved==null || saved.Value.Device==active.Device,"Saved mode belongs to a different display");
        Console.WriteLine($"PASS  Windows primary display read-only, {active.Width}x{active.Height}, saved mode available={saved!=null}");
        return 0;
    }
    // Explicit opt-in integration against the host already configured for this app.
    // Report status only. Do not dump the profile, keys, screen contents or hardware details.
    if (args is ["--check-linked", var address])
    {
        var ip=Addresses.Parse(address);
        var prefs=Preferences.Load();
        if (ip.ToString()!=prefs.RemoteAddress) throw new InvalidOperationException("Unexpected target");
        var desktop=PairedDesktop.Open(ip);
        Console.WriteLine($"Desktop pairing recognized: {desktop!=null}");
        using var preview=new PreviewSession(ip,desktop,prefs.GetKey(ip.ToString()));
        using var timeout=new CancellationTokenSource(TimeSpan.FromSeconds(12));
        var frame=await preview.FrameAsync(timeout.Token);
        if (preview.UsesPairing) Console.WriteLine(frame.Size);
        var sample=await preview.MonitorAsync(timeout.Token);
        Console.WriteLine($"Frame available: {frame.Bytes.Length>0}; monitoring: {sample.MemoryTotalGb>0}; desktop mTLS: {preview.UsesPairing}");
        return 0;
    }
    PairedDesktopTests.Run();
    SunshineClientsTests.Run();
    TestHostLaunch();
    WindowsDisplayTests.Run();
    DisplayHoldTests.Run();
    TestPreviewCodes();
    if (args is ["--codes-only"]) return 0;
    TestMoonlight();
    TestSunshine();
    await TestPreviewAsync();
    Console.WriteLine("PASS  All RemotePC integration checks");
    return 0;
}
catch (Exception error)
{
    Console.Error.WriteLine($"FAIL  {error.GetType().Name}: {error.Message}");
    return 1;
}

static void Check(bool condition, string description)
{
    if (!condition) throw new InvalidOperationException(description);
}

static void Reject(Action operation)
{
    try { operation(); }
    catch (ArgumentException) { return; }
    throw new InvalidOperationException("Invalid input was accepted.");
}

static void TestHostLaunch()
{
    const string owner="S-1-5-21-1234", ip="192.168.1.10";
    var prefs=new Preferences();
    HostLaunch Plan(string[] args, bool admin=false, bool installed=true, string user=owner) =>
        HostLaunch.Plan(args,prefs,installed,admin,user);
    Check(Plan([])==default && Plan(["--client"])==default,"A default IP or Sunshine alone must not elevate");
    Check(Plan(["--host"]) is { Host:true, RequestAdmin:true, Restore:false },"Explicit host launch");
    Check(!Plan(["--start-host"]).RequestAdmin && !Plan(["--start-host"]).Restore,"Fresh host tried to share");
    prefs.StartHosting=true;
    prefs.BindAddress=ip;
    Check(Plan([])==default && !Plan(["--start-host"]).Restore,"Legacy sharing was treated as desktop consent");
    prefs.PairedSharing=true;
    Check(Plan([]) is { Host:true, RequestAdmin:true, Restore:false },"Double-click on a known host");
    Check(Plan([],true) is { Host:true, RequestAdmin:false, Restore:false },"Repeated UAC or sharing on manual launch");
    Check(Plan(["--client"])==default && Plan(["--host","--other"])==default,"Unexpected elevation arguments");
    Check(Plan([],installed:false)==default && !Plan(["--start-host"],installed:false).Restore,"Missing Sunshine");
    Check(Plan(["--host","--after-uac"]) is { Host:true, RequestAdmin:false, Restore:false },"UAC re-launch loop");
    var request=HostLaunch.AdminRequest(@"C:\Apps With Spaces\RemotePC.exe",null,owner);
    Check(request.UseShellExecute && request.Verb=="runas" && request.ArgumentList.SequenceEqual(new[]{"--host","--after-uac"}),
        "Manual restart must only request the host window");
    try
    {
        HostLaunch.AdminRequest(@"C:\dotnet.exe",null,owner);
        throw new Exception("Non-app executable allowed");
    }
    catch (InvalidOperationException) { }
    var auto=HostLaunch.AdminRequest(@"C:\Apps\RemotePC.exe",ip,owner).ArgumentList.ToArray();
    Check(Plan(["--start-host"]).RequestAdmin && Plan(auto,true).Restore && !Plan(auto,true).RequestAdmin,
        "Approved host should recheck resume after UAC");
    Check(!Plan(auto).RequestAdmin && !Plan(auto).Restore && !Plan(auto,true,user:owner+"5").Restore,
        "Unexpected resume after missing elevation or account change");
    prefs.BindAddress="192.168.1.11";
    Check(!Plan(auto,true).Restore,"Address changed while elevating");
    prefs.BindAddress=ip;
    prefs.StartHosting=false;
    Check(!Plan(auto,true).Restore && !Plan(["--start-host"]).RequestAdmin && Plan([]).RequestAdmin,
        "Stopped host should still offer admin mode but not restore sharing");
    prefs.StartHosting=true;
    foreach (var bad in new string?[]{ null, "", "127.0.0.1", "0.0.0.0", "239.1.1.1", "garbage" })
    {
        prefs.BindAddress=bad;
        Check(Plan([])==default && !Plan(["--start-host"]).Restore,"Invalid host address accepted");
    }
    Console.WriteLine("PASS  Host-only elevation, cancellation fallback, profile, consent, address and argument checks");
}

static string Encode(byte[] data) => Convert.ToBase64String(data).TrimEnd('=').Replace('+','-').Replace('/','_');
static void TestPreviewCodes()
{
    string code = $"RP1.{Encode(RandomNumberGenerator.GetBytes(32))}.{Encode(RandomNumberGenerator.GetBytes(24))}";
    Check(code.Length == 80 && PreviewClient.CodeLength == 80 && code.StartsWith("RP1."),
        "Preview code length or prefix changed");
    Check(PreviewClient.IsValidCode(code) && PreviewClient.IsValidCode(" \r\n" + code + "\r\n"),
        "Valid copied code rejected");
    foreach (string invalid in new[] { "", "1234", "12345", code[..79], code + "x",
        "RP2." + code[4..], code[..79] + "!", code[..47] + "-" + code[48..] })
    {
        Check(!PreviewClient.IsValidCode(invalid), "Malformed preview code passed format validation");
        Reject(() => new PreviewClient(IPAddress.Loopback, invalid));
    }
    Console.WriteLine("PASS  Preview code format, length, PIN rejection and pasted whitespace");
}

static void TestMoonlight()
{
    const string ip = "192.168.1.20";
    static string[] Build(string address = ip, int width = 2560, int fps = 120, int mbps = 85,
        bool full = true, bool hardware = true, string codec = "auto", string app = "Desktop") =>
        MoonlightClient.StreamArguments(address, width, 1440, fps, mbps, full, hardware, codec, app);
    static string Option(string[] cli, string option)
    {
        int index = Array.IndexOf(cli, option);
        Check(index >= 0 && index + 1 < cli.Length, $"Missing argument {option}");
        return cli[index + 1];
    }

    var args = Build();
    Check(args.Take(3).SequenceEqual(new[] { "stream", ip, "Desktop" }), "Wrong stream target");
    Check(Option(args, "--resolution") == "2560x1440" && Option(args, "--fps") == "120"
        && Option(args, "--bitrate") == "85000", "Resolution, FPS or bitrate conversion failed");
    Check(Option(args, "--display-mode") == "fullscreen" && Option(args, "--video-decoder") == "hardware"
        && Option(args, "--video-codec") == "auto", "Incorrect full-screen hardware stream");
    Check(args.Contains("--game-optimization") && args.Contains("--no-quit-after")
        && args.Contains("--no-absolute-mouse"), "Missing Sunshine or gameplay flags");
    foreach (var codec in new[] { "H.264", "HEVC", "AV1" })
    {
        var window = Build(full: false, hardware: false, codec: codec, app: "Steam Big Picture");
        Check(window[2] == "Steam Big Picture" && Option(window, "--display-mode") == "windowed"
            && Option(window, "--video-decoder") == "auto" && Option(window, "--video-codec") == codec,
            "Windowed stream or app name mismatch");
    }
    Reject(() => Build("--help"));
    Reject(() => Build(width: 1919));
    Reject(() => Build(fps: 0));
    Reject(() => Build(mbps: 501));
    Reject(() => Build(codec: "invalid"));
    Reject(() => Build(app: "--quit-after"));
    Console.WriteLine("PASS  Moonlight CLI arguments and validation (no processes launched)");
}

static void TestSunshine()
{
    var directory = Directory.CreateTempSubdirectory("RemotePC.Tests-");
    var file = Path.Combine(directory.FullName, "sunshine.conf");
    var backup = file + ".remotepc.bak";
    try
    {
        const string original = "# 游戏主机\r\nport = 47989\r\nencoder = software\r\n"
            + "dd_resolution_option = disabled\r\ndd_resolution_option = manual\r\n"
            + "dd_refresh_rate_option = auto\r\noutput_name = test-monitor";
        File.WriteAllText(file, original, new UTF8Encoding(true));
        var oldBytes = File.ReadAllBytes(file);
        var update = SunshineManager.UpdateConfig(file, false);
        Check(update.Success && File.Exists(backup), "Temporary Sunshine update failed: " + update.Message);
        Check(File.ReadAllBytes(backup).SequenceEqual(oldBytes), "Backup differs from original");
        string configured = File.ReadAllText(file);
        var lines = File.ReadAllLines(file);
        string[] expected = ["# 游戏主机", "port = 47989", "output_name = test-monitor",
            "dd_configuration_option = ensure_active", "dd_resolution_option = auto",
            "dd_config_revert_on_disconnect = enabled", "dd_refresh_rate_option = disabled"];
        Check(expected.All(lines.Contains) && !lines.Contains("encoder = software")
            && lines.Count(s => s.StartsWith("dd_resolution_option")) == 1,
            "Unexpected display, encoder or unrelated Sunshine settings");
        Check(SunshineManager.UpdateConfig(file, false).Success && File.ReadAllText(file) == configured,
            "Second update was not idempotent");

        File.AppendAllText(file, "\r\n# Changed by another editor");
        var edited = File.ReadAllBytes(file);
        Check(!SunshineManager.UpdateConfig(file, true).Success && File.ReadAllBytes(file).SequenceEqual(edited)
            && File.ReadAllBytes(backup).SequenceEqual(oldBytes), "Restore overwrote a later edit");
        File.WriteAllText(file, configured);
        Check(SunshineManager.UpdateConfig(file, true).Success && File.ReadAllBytes(file).SequenceEqual(oldBytes)
            && !File.Exists(backup), "Original bytes were not restored");
        Check(!SunshineManager.UpdateConfig(file, true).Success, "Restore accepted a missing backup");
        Console.WriteLine("PASS  Sunshine temporary config, idempotence, edit conflict and byte-exact restore");
    }
    finally
    {
        File.Delete(file);
        File.Delete(backup);
        directory.Delete();
    }
}

static async Task TestPreviewAsync()
{
    var loopback = IPAddress.Loopback;
    int port;
    using (var probe = new TcpListener(loopback, 0))
    {
        probe.Start();
        port = ((IPEndPoint)probe.LocalEndpoint).Port;
    }
    var endpoint = new IPEndPoint(loopback, port);
    static IPEndPoint[] Listeners() => IPGlobalProperties.GetIPGlobalProperties().GetActiveTcpListeners();

    using var keys = new TestPairing();
    using var serverCertificate= TlsIdentity.LoadServer(keys.Folder);
    var clients=new SunshineClients(keys.State);
    using var sensors = new HardwareMonitor();
    using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(30));
    var ct = timeout.Token;
    Reject(() => new PreviewClient(loopback, "RP1.incomplete", port));
    Reject(() => new PreviewClient(IPAddress.Any, "invalid", port));
    Reject(() => Addresses.Parse("192.168.1"));
    Reject(() => Addresses.Parse("203.0.113.12"));
    using var client = new PreviewSession(loopback, keys.Pair(), null, port);
    var display=new DisplayHoldTests.Rig();
    var id=Guid.NewGuid();
    await using (var host = new PreviewHost(loopback, serverCertificate, clients, sensors, port,display.Hold))
    {
        await host.StartAsync().WaitAsync(ct);
        var listeners = Listeners().Where(e => e.Port == port).ToArray();
        Check(listeners.Length == 1 && listeners[0].Equals(endpoint), "Preview listener was not loopback-only");
        async Task Denied(Func<Task> request)
        {
            try { await request(); }
            catch (HttpRequestException) { return; }
            throw new InvalidOperationException("Unauthorized request reached preview data");
        }
        using var unknown = new PreviewClient(loopback, keys.Pair(otherClient:true), port);
        await Denied(() => unknown.MonitorAsync(ct));
        await Denied(() => unknown.FrameAsync(ct));
        using var missing = new PreviewClient(loopback, keys.LegacyCode, port);
        await Denied(() => missing.FrameAsync(ct));
        using var wrongPin = new PreviewClient(loopback, keys.Pair(otherHost:true), port);
        await Denied(() => wrongPin.MonitorAsync(ct));
        Check(wrongPin.WrongIdentity, "Client did not reject a mismatched host");
        Check(host.LastViewer == null && host.LastViewedAt == 0, "An unauthorized request was counted as a view");
        Check(await client.HoldAsync(id,1920,1080,ct)!=null && !display.Hold.Active, "Control allowed before first frame");
        Console.WriteLine("PASS  mTLS rejects other devices, legacy-only credentials and wrong server pins");
        var sample = await client.MonitorAsync(ct);
        Check(!string.IsNullOrWhiteSpace(sample.CpuName) && !string.IsNullOrWhiteSpace(sample.GpuName)
            && sample.MemoryTotalGb is > 0 && sample.MemoryUsedGb is >= 0
            && sample.MemoryUsedGb <= sample.MemoryTotalGb, "Missing or invalid CPU/GPU/RAM data");
        Check(sample.CpuPercent is >= 0 and <= 100 && sample.GpuPercent is null or >= 0 and <= 100
            && sample.EncoderPercent is null or >= 0 and <= 100, "Invalid utilization");
        Check(sample.CpuTempC is null or > 0 and < 150 && sample.GpuTempC is null or >= 0 and < 150,
            "Invalid temperatures");
        Check(host.LastViewer == loopback.ToString() && host.LastViewedAt > 0 && !client.WrongIdentity,
            "Authorized viewer not recorded");
        Console.WriteLine($"PASS  CPU and memory, GPU load available={sample.GpuPercent.HasValue}, "
            + $"GPU temperature available={sample.GpuTempC.HasValue}, CPU temperature available={sample.CpuTempC.HasValue}");

        var frame = await client.FrameAsync(ct);
        Check(frame.Bytes.Length > 0, "Preview returned no frame. Run from an unlocked Windows desktop.");
        using var stream = new MemoryStream(frame.Bytes, writable: false);
        using var image = System.Drawing.Image.FromStream(stream, false, true);
        Check(image.RawFormat.Guid == ImageFormat.Jpeg.Guid && image.Width is > 0 and <= 768
            && image.Height is > 0 and <= 432, "Invalid preview JPEG or image dimensions");
        var size = frame.Size.Split('×');
        Check(size.Length == 2 && int.TryParse(size[0], out int width) && int.TryParse(size[1], out int height)
            && width >= image.Width && height >= image.Height, "Invalid source screen dimensions");
        Console.WriteLine($"PASS  In-memory JPEG {image.Width}x{image.Height} from {frame.Size}");
        Check(await client.HoldAsync(id,1920,1080,ct)==null && display.Current.Width==1920,"mTLS display request failed");
        using var second=new PreviewSession(loopback,keys.Pair(),null,port);
        await second.FrameAsync(ct);
        Check(await second.ReleaseAsync(Guid.NewGuid(),ct)!=null && display.Hold.Active,"Different session released display");
        Check(await client.ReleaseAsync(id,ct)==null && display.Current.Width==3840,"Closing preview failed to restore 4K");
        Check(await client.HoldAsync(id,1921,1080,ct)!=null && !display.Hold.Active,"Malformed resolution accepted");
        Check(await client.HoldAsync(id,1920,1080,ct)==null && display.Hold.Active,"Unable to renew display control");
        keys.SetEnabled(false);
        Check(await second.HoldAsync(id,2560,1440,ct)!=null && display.Current.Width==1920,"Revoked client controlled display");
        display.Advance(DisplayHold.TimeoutMs);
        Check(!display.Hold.Active && display.Current.Width==3840,"Lost connection did not restore display");
        await Denied(() => client.MonitorAsync(ct));
        await Denied(() => client.FrameAsync(ct));
        keys.SetEnabled(true);
        await client.MonitorAsync(ct);
        File.WriteAllText(keys.State,"{}");
        await Denied(() => client.FrameAsync(ct));
        keys.SetEnabled(true);
        Console.WriteLine("PASS  Active mTLS preview stops on revocation and loss of pairing state");
        Check(await client.HoldAsync(id,1920,1080,ct)==null,"Failed final hold");
    }
    Check(!display.Hold.Active && display.Current.Width==3840,"Host shutdown did not release display");
    Check(!Listeners().Contains(endpoint), "Preview listener remained active after disposal");
    try
    {
        await client.MonitorAsync(ct);
        throw new InvalidOperationException("Existing client could still access the disposed server");
    }
    catch (HttpRequestException e) when (e.HttpRequestError == HttpRequestError.ConnectionError) { }
    Console.WriteLine("PASS  Listener stopped and existing client disconnected");
    await using (var readOnly=new PreviewHost(loopback,serverCertificate,clients,sensors,port))
    {
        await readOnly.StartAsync().WaitAsync(ct);
        using var viewer=new PreviewSession(loopback,keys.Pair(),null,port);
        await viewer.FrameAsync(ct);
        Check((await viewer.HoldAsync(id,1920,1080,ct))?.Contains("仅允许查看")==true,"Old consent allowed control");
        Console.WriteLine("PASS  mTLS display activation, isolated sessions, explicit restore, timeout and old read-only consent");
    }
    await keys.CheckMigrationAsync(port,ct);
}
