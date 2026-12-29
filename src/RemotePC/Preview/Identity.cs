using System.Security.Cryptography;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Text;
using System.Text.Json;

namespace RemotePC.Preview;

internal static class LocalStore
{
    public static readonly string DirectoryPath = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "RemotePC");

    public static byte[] Protect(byte[] data) => ProtectedData.Protect(data, null, DataProtectionScope.CurrentUser);
    public static byte[] Unprotect(byte[] data) => ProtectedData.Unprotect(data, null, DataProtectionScope.CurrentUser);
    public static void Write(string file, byte[] data)
    {
        Directory.CreateDirectory(DirectoryPath);
        var temp = Path.Combine(DirectoryPath,Path.GetRandomFileName());
        File.WriteAllBytes(temp, data);
        File.Move(temp, Path.Combine(DirectoryPath,file), true);
    }
}

internal sealed class Preferences
{
    const string FileName = "preferences.json";
    public string RemoteAddress { get; set; } = "";
    public string Resolution { get; set; } = "1920 × 1080";
    public int Fps { get; set; } = 60;
    public int Mbps { get; set; } = 25;
    public string Codec { get; set; } = "自动";
    public bool Fullscreen { get; set; } = true;
    public bool HardwareDecode { get; set; } = true;
    public string? BindAddress { get; set; }
    public string? SavedAddress { get; set; }
    public string? ProtectedKey { get; set; }
    public bool StartHosting { get; set; }
    // Old autostart consent applied only to the legacy token, not all paired devices.
    public bool PairedSharing { get; set; }
    // Old read-only sharing must not acquire display control on unattended upgrade.
    public bool DisplaySharing { get; set; }
    public HashSet<string> HoldDisplayHosts { get; set; } = [];
    public static Preferences Load()
    {
        try { return JsonSerializer.Deserialize<Preferences>(File.ReadAllBytes(Path.Combine(LocalStore.DirectoryPath,FileName))) ?? new(); }
        catch { return new(); }
    }
    public string GetKey(string ip)
    {
        if (ip != SavedAddress || string.IsNullOrEmpty(ProtectedKey)) return "";
        try { return Encoding.UTF8.GetString(LocalStore.Unprotect(Convert.FromBase64String(ProtectedKey))); }
        catch { return ""; }
    }
    public void Remember(string ip, string key)
    {
        SavedAddress = ip;
        ProtectedKey = string.IsNullOrWhiteSpace(key) ? null :
            Convert.ToBase64String(LocalStore.Protect(Encoding.UTF8.GetBytes(key)));
    }
    public void Save() => LocalStore.Write(FileName, JsonSerializer.SerializeToUtf8Bytes(this));
}

internal static class Addresses
{
    public const int Port = 49365;
    public static bool Private(IPAddress address)
    {
        if (address.AddressFamily != AddressFamily.InterNetwork) return false;
        var b = address.GetAddressBytes();
        return b[0] == 10 || b[0] == 127 || b[0] == 172 && b[1] is >= 16 and <= 31
            || b[0] == 192 && b[1] == 168 || b[0] == 100 && b[1] is >= 64 and <= 127;
    }
    public static string[] Local() => NetworkInterface.GetAllNetworkInterfaces()
        .Where(n => n.OperationalStatus == OperationalStatus.Up)
        .OrderByDescending(n => n.GetIPProperties().GatewayAddresses.Count > 0)
        .SelectMany(n => n.GetIPProperties().UnicastAddresses)
        .Where(a => Private(a.Address) && !IPAddress.IsLoopback(a.Address))
        .Select(a => a.Address.ToString()).Distinct().ToArray();
    public static IPAddress Parse(string input)
    {
        if (IPAddress.TryParse(input.Trim(),out var ip) && ip.ToString()==input.Trim() && Private(ip)) return ip;
        throw new ArgumentException("请输入局域网或 VPN 的完整 IPv4 地址。");
    }
}

internal static class LegacyCode
{
    internal static byte[] Decode(string text) => Convert.FromBase64String(text.Replace('-','+').Replace('_','/').PadRight((text.Length+3)/4*4,'='));
}
