using Microsoft.Win32;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;

namespace RemotePC.Host;

public sealed record SunshineStatus(bool Installed, bool ServiceRunning, bool IsRdp,
    bool AutoResolution, bool HasBackup, string Version, string Display, string Encoder,
    string ConfigPath, string Advice, int WebPort, string[] SupportedResolutions);

public sealed record SunshineResult(bool Success, bool NeedsElevation, string Message);

/// <summary>Host diagnostics are read-only. Only the two explicit local actions edit sunshine.conf.</summary>
public static class SunshineManager
{
    private const string ServiceName = "SunshineService";
    private const string BackupSuffix = ".remotepc.bak";
    private const string MinVersion = "2025.628.4510"; // First stable release with revert on disconnect.
    private static readonly UTF8Encoding Utf8 = new(false, true);
    private static readonly Regex Setting = new(@"^[ \t]*(?<key>[a-z_0-9]+)[ \t]*=[ \t]*(?<value>[^#\r\n]*)[^\r\n]*",
        RegexOptions.Multiline | RegexOptions.CultureInvariant | RegexOptions.NonBacktracking);

    public static SunshineStatus Inspect()
    {
        var folder = InstallFolder();
        var exe = Path.Combine(folder, "sunshine.exe");
        var config = Path.Combine(folder, "config", "sunshine.conf");
        var installed = File.Exists(exe);
        var running = IsServiceRunning();
        var rdp = IsRemoteSession();
        var (display, modes) = DisplayModes();
        var advice = new List<string>();
        string version = "";
        string? conf = null;
        if (!installed)
            advice.Add("请在游戏主机安装 Windows x64 版 Sunshine。");
        else
        {
            if (!running)
                advice.Add("请在 Windows 服务中启动 SunshineService。");
            else if (GetSystemValue(@"Services\" + ServiceName, "Start") is int start && start != 2)
                advice.Add("若需开机串流，请将 SunshineService 设为自动启动。");

            try
            {
                version = FileVersionInfo.GetVersionInfo(exe).ProductVersion ?? "";
                conf = ReadConfig(config);
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException
                or System.ComponentModel.Win32Exception)
            {
                advice.Add("请检查 Sunshine 的安装位置、配置文件和读取权限。");
            }
        }

        var settings = new Dictionary<string, string>(StringComparer.Ordinal);
        // Sunshine processes the first occurrence of each key.
        foreach (Match line in Setting.Matches(conf ?? ""))
            settings.TryAdd(line.Groups["key"].Value, line.Groups["value"].Value.Trim());
        var enabled = settings.GetValueOrDefault("dd_configuration_option") is
            "verify_only" or "ensure_active" or "ensure_primary" or "ensure_only_display";
        var auto = enabled && settings.GetValueOrDefault("dd_resolution_option", "auto") == "auto";
        var encoder = settings.GetValueOrDefault("encoder") switch
        {
            "nvenc" => "NVIDIA NVENC",
            "quicksync" => "Intel Quick Sync",
            "amdvce" => "AMD AMF",
            "software" => "CPU 软件编码",
            "" or null => "自动 · 硬编优先",
            _ => "自定义编码器"
        };
        int port = int.TryParse(settings.GetValueOrDefault("port"), out var p) && p is >= 1019 and <= 65514
            ? p + 1 : 47990;
        if (rdp)
            advice.Add("当前为远程桌面会话。请断开 RDP，再通过 Moonlight 的 Desktop 登录主机。");
        if (modes.Length == 0)
            advice.Add("主屏未报告可用模式。请检查屏幕连接或使用支持目标分辨率的显示模拟器。");
        else if (!string.IsNullOrEmpty(settings.GetValueOrDefault("output_name")))
            advice.Add("Sunshine 已指定屏幕，请在该屏幕上确认支持的分辨率。");
        if (settings.GetValueOrDefault("encoder") == "software")
            advice.Add("当前强制 CPU 编码，建议切回自动选择。");
        if (conf != null && !Supported(version))
            advice.Add("请更新 Sunshine 再启用自动匹配。");
        else if (conf != null && !auto)
            advice.Add("启用分辨率匹配后，请重启 Sunshine 服务。");
        if (advice.Count == 0)
            advice.Add("请选择主机显示器支持的分辨率。更改配置后需重启 Sunshine。");
        return new(installed, running, rdp, auto, File.Exists(config + BackupSuffix),
            version, display, encoder, config, string.Join(" ", advice), port, modes);
    }

    public static SunshineResult EnableAutoResolution() => Update(false);
    public static SunshineResult RestoreBackup() => Update(true);
    internal static bool IsInstalled() => File.Exists(Path.Combine(InstallFolder(), "sunshine.exe"));

    private static SunshineResult Update(bool restore)
    {
        var status = Inspect();
        if (!status.Installed) return new(false, false, "未找到 Sunshine 安装目录。");
        if (!restore && !Supported(status.Version))
            return new(false, false, $"请先安装 Sunshine {MinVersion} 或更新版本，以支持断开时恢复显示。");
        return UpdateConfig(status.ConfigPath, restore);
    }

    private static bool Supported(string version) =>
        Version.TryParse(version.TrimStart('v').Split('-', '+')[0], out var v) && v >= Version.Parse(MinVersion);

    // Use the same directory and volume for ReplaceFileW. Preserve the original bytes and ACLs,
    // and refuse to discard configuration changes made in the Sunshine UI after our edit.
    internal static SunshineResult UpdateConfig(string path, bool restore)
    {
        var backup = path + BackupSuffix;
        try
        {
            var original = ReadConfig(path);
            if (restore)
            {
                if (!File.Exists(backup)) return new(false, false, "没有找到 RemotePC 的配置备份。");
                if (original != Configure(ReadConfig(backup)))
                    return new(false, false, $"配置或备份已另行修改。为保留新设置，请手动对照备份恢复。\n{backup}");
                File.Replace(backup, path, null);
                return new(true, false, "原始配置已还原。结束串流后，请重启 Sunshine 服务。");
            }

            var updated = Configure(original);
            if (original == updated)
                return new(true, false, "已使用推荐配置。若尚未生效，请重启 Sunshine 服务。");
            if (File.Exists(backup))
                return new(false, false, $"已存在备份，请先还原或另存后移走原备份。\n{backup}");

            var temp = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
            try
            {
                using (var stream = new FileStream(temp, FileMode.CreateNew, FileAccess.Write, FileShare.None))
                {
                    stream.Write(Utf8.GetBytes(updated));
                    stream.Flush(true);
                }
                if (ReadConfig(path) != original || File.Exists(backup))
                    return new(false, false, "配置已被其他程序更新。请刷新后重试。");
                File.Replace(temp, path, backup);
            }
            finally
            {
                if (File.Exists(temp)) File.Delete(temp);
            }
            return new(true, false, $"已保存。请先结束串流，再重启 Sunshine 服务。\n原配置备份在 {backup}");
        }
        catch (UnauthorizedAccessException)
        {
            return new(false, true, "写入 Sunshine 配置需要管理员权限。");
        }
        catch (Exception e) when (e is IOException or ArgumentException or NotSupportedException)
        {
            return new(false, false, $"无法更新 Sunshine 配置。{e.Message}");
        }
    }

    private static string ReadConfig(string path)
    {
        if ((File.GetAttributes(path) & FileAttributes.ReparsePoint) != 0)
            throw new IOException("请直接编辑链接指向的配置文件。");
        var content = Utf8.GetString(File.ReadAllBytes(path));
        if (content.Contains('\0')) throw new IOException("请检查配置文件是否为 UTF-8 文本。");
        return content.TrimStart('\uFEFF');
    }

    internal static string Configure(string original)
    {
        var options = new Dictionary<string, string>
        {
            ["dd_configuration_option"] = "ensure_active",
            ["dd_resolution_option"] = "auto",
            // Avoid requesting unsupported resolution/refresh combinations and HDR transitions.
            ["dd_refresh_rate_option"] = "disabled",
            ["dd_hdr_option"] = "disabled",
            ["dd_config_revert_on_disconnect"] = "enabled",
            ["dd_config_revert_delay"] = "3000"
        };
        var newline = original.Contains("\r\n") ? "\r\n" : "\n";
        var written = new HashSet<string>();
        var result = Setting.Replace(original, line =>
        {
            string key = line.Groups["key"].Value;
            if (key == "encoder" && line.Groups["value"].Value.Trim() == "software")
                return "# RemotePC: " + line.Value;
            if (!options.TryGetValue(key, out var value)) return line.Value;
            if (!written.Add(key)) return "# RemotePC: " + line.Value;
            var entry = $"{key} = {value}";
            return line.Value == entry ? entry : "# RemotePC: " + line.Value + newline + entry;
        });
        foreach (var (key, value) in options)
        {
            if (written.Contains(key)) continue;
            if (result.Length != 0 && !result.EndsWith('\n')) result += newline;
            result += $"{key} = {value}{newline}";
        }
        return result;
    }

    private static string InstallFolder()
    {
        // Only examine the machine-wide service registration and the official default location.
        if (GetSystemValue(@"Services\" + ServiceName, "ImagePath") is string servicePath)
        {
            var binary = servicePath.Trim().Trim('"');
            if (Path.IsPathFullyQualified(binary) && binary.EndsWith(@"\tools\sunshinesvc.exe",
                StringComparison.OrdinalIgnoreCase) && File.Exists(binary))
                return Path.GetDirectoryName(Path.GetDirectoryName(binary))!;
        }
        return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "Sunshine");
    }

    private static object? GetSystemValue(string subkey, string name)
    {
        try
        {
            using var key = Registry.LocalMachine.OpenSubKey(@"SYSTEM\CurrentControlSet\" + subkey);
            return key?.GetValue(name);
        }
        catch (Exception e) when (e is UnauthorizedAccessException or IOException or System.Security.SecurityException)
        {
            return null;
        }
    }

    internal static bool IsRemoteSession()
    {
        if (GetSystemMetrics(0x1000) != 0) return true; // SM_REMOTESESSION
        using var app = Process.GetCurrentProcess();
        return GetSystemValue(@"Control\Terminal Server", "GlassSessionId") is int id && app.SessionId != id;
    }

    private static bool IsServiceRunning()
    {
        var manager = OpenSCManagerW(null, null, 1); // SC_MANAGER_CONNECT
        if (manager == 0) return false;
        try
        {
            var service = OpenServiceW(manager, ServiceName, 4); // SERVICE_QUERY_STATUS
            if (service == 0) return false;
            try { return QueryServiceStatus(service, out var status) && status.CurrentState == 4; }
            finally { CloseServiceHandle(service); }
        }
        finally { CloseServiceHandle(manager); }
    }

    internal static string CurrentDisplay()
    {
        var mode = new DevMode { Size = (ushort)Marshal.SizeOf<DevMode>() };
        if (!EnumDisplaySettingsW(null, -1, ref mode) || mode.Width == 0 || mode.Height == 0)
            return "无可用主屏";
        return $"{mode.Width} × {mode.Height}" + (mode.Hz > 1 ? $" · {mode.Hz} Hz" : "");
    }

    private static (string, string[]) DisplayModes()
    {
        var name = CurrentDisplay();
        var mode = new DevMode { Size = (ushort)Marshal.SizeOf<DevMode>() };
        var modes = new HashSet<(int Width, int Height)>();
        for (int i = 0; EnumDisplaySettingsW(null, i, ref mode); i++)
            if (mode.Bpp >= 32 && mode.Width > 0 && mode.Height > 0)
                modes.Add((mode.Width, mode.Height));
        return (name, modes.OrderDescending().Select(m => $"{m.Width}x{m.Height}").ToArray());
    }

    // Fixed offsets in the Win32 DEVMODEW and SERVICE_STATUS structures, including unused fields.
    [StructLayout(LayoutKind.Explicit, Size = 220)]
    private struct DevMode
    {
        [FieldOffset(68)] public ushort Size;
        [FieldOffset(168)] public int Bpp;
        [FieldOffset(172)] public int Width;
        [FieldOffset(176)] public int Height;
        [FieldOffset(184)] public int Hz;
    }

    [StructLayout(LayoutKind.Explicit, Size = 28)]
    private struct ServiceStatus
    {
        [FieldOffset(4)] public int CurrentState;
    }

    [DllImport("user32.dll", ExactSpelling = true)]
    private static extern int GetSystemMetrics(int index);
    [DllImport("user32.dll", ExactSpelling = true, CharSet = CharSet.Unicode)]
    private static extern bool EnumDisplaySettingsW(string? device, int index, ref DevMode mode);
    [DllImport("advapi32.dll", ExactSpelling = true, CharSet = CharSet.Unicode)]
    private static extern nint OpenSCManagerW(string? machine, string? database, uint access);
    [DllImport("advapi32.dll", ExactSpelling = true, CharSet = CharSet.Unicode)]
    private static extern nint OpenServiceW(nint manager, string name, uint access);
    [DllImport("advapi32.dll", ExactSpelling = true)]
    private static extern bool QueryServiceStatus(nint service, out ServiceStatus status);
    [DllImport("advapi32.dll", ExactSpelling = true)]
    private static extern bool CloseServiceHandle(nint handle);
}
