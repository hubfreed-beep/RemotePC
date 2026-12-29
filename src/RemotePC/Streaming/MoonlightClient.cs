using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Net;
using System.Net.Sockets;

namespace RemotePC.Streaming;

/// <summary>Moonlight Qt 6.2 controls the video, audio and input session in its own process.</summary>
public static class MoonlightClient
{
    public static string? FindExecutable()
    {
        // Do not search PATH or the current working directory for an executable.
        string[] candidates =
        [
            Path.Combine(AppContext.BaseDirectory, "Moonlight", "Moonlight.exe"),
            Path.Combine(AppContext.BaseDirectory, "vendor", "Moonlight", "Moonlight.exe"),
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "Moonlight Game Streaming", "Moonlight.exe"),
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "Moonlight", "Moonlight.exe"),
        ];
        return candidates.FirstOrDefault(path => Path.IsPathFullyQualified(path) && File.Exists(path));
    }

    public static Process StartGui() => Start();

    // Moonlight generates and displays a fresh four-digit PIN. The host confirms it locally.
    // The user can close either the success or failure dialog, so exit code 0 alone is inconclusive.
    public static Process StartPair(string ip) => Start("pair", Address(ip));

    /// <summary>Explicitly ends the running host app. Never use this as a disconnect shortcut.</summary>
    public static Process StartQuit(string ip) => Start("quit", Address(ip));

    public static Process StartStream(string ip, int width, int height, int fps, int bitrateMbps,
        bool fullscreen = true, bool hardwareDecode = true, string codec = "auto", string app = "Desktop")
        => Start(StreamArguments(ip, width, height, fps, bitrateMbps, fullscreen, hardwareDecode, codec, app));

    internal static string[] StreamArguments(string ip, int width, int height, int fps, int bitrateMbps,
        bool fullscreen, bool hardwareDecode, string codec, string app)
    {
        if (width <= 0 || height <= 0 || width % 2 != 0 || height % 2 != 0)
            throw new ArgumentException("串流分辨率的宽和高必须是正偶数。");
        if (fps is < 10 or > 480)
            throw new ArgumentException("串流帧率须在 10 到 480 FPS 之间。");
        if (bitrateMbps is < 1 or > 500)
            throw new ArgumentException("串流码率须在 1 到 500 Mbps 之间。");
        if (string.IsNullOrWhiteSpace(app) || app.TrimStart().StartsWith('-') || app.Any(char.IsControl))
            throw new ArgumentException("请填写 Sunshine 中的应用名称，例如 Desktop。");

        string videoCodec = codec.Trim().ToUpperInvariant() switch
        {
            "AUTO" => "auto",
            "H.264" or "H264" => "H.264",
            "HEVC" or "H.265" or "H265" => "HEVC",
            "AV1" => "AV1",
            _ => throw new ArgumentException("请选择自动、H.264、HEVC 或 AV1。")
        };

        return
        [
            "stream", Address(ip), app.Trim(),
            "--resolution", FormattableString.Invariant($"{width}x{height}"),
            "--fps", fps.ToString(CultureInfo.InvariantCulture),
            "--bitrate", (bitrateMbps * 1000).ToString(CultureInfo.InvariantCulture),
            "--display-mode", fullscreen ? "fullscreen" : "windowed",
            "--video-decoder", hardwareDecode ? "hardware" : "auto",
            "--video-codec", videoCodec,
            "--game-optimization", // Sunshine's automatic resolution matching uses this flag.
            "--no-absolute-mouse", // Preserve relative motion for camera controls in games.
            "--no-quit-after",     // Leave the host app running when the local stream closes.
            "--keep-awake"
        ];
    }

    private static string Address(string ip)
    {
        ip = ip.Trim();
        if (!IPAddress.TryParse(ip, out var address)
            || (address.AddressFamily == AddressFamily.InterNetwork && ip != address.ToString())
            || address.Equals(IPAddress.Any) || address.Equals(IPAddress.IPv6Any)
            || address.Equals(IPAddress.Broadcast) || address.IsIPv6Multicast)
            throw new ArgumentException("请输入远程电脑的完整 IP 地址，例如 192.168.1.20。");
        return address.ToString();
    }

    private static Process Start(params string[] arguments)
    {
        var executable = FindExecutable()
            ?? throw new FileNotFoundException("未找到 Moonlight。请完整解压程序包，保留其中的 Moonlight 文件夹。");
        var directory = Path.GetDirectoryName(executable)!;
        try
        {
            if (File.Exists(Path.Combine(directory, "portable.dat")))
            {
                // Qt reads portable.dat from the working directory. Keep host keys and logs
                // out of the distributable directory and survive upgrades of the portable app.
                directory = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                    "RemotePC", "Moonlight");
                Directory.CreateDirectory(directory);
                var marker = Path.Combine(directory, "portable.dat");
                if (!File.Exists(marker))
                    File.WriteAllBytes(marker, []);
            }

            var info = new ProcessStartInfo(executable) { UseShellExecute = false, WorkingDirectory = directory };
            foreach (string argument in arguments)
                info.ArgumentList.Add(argument);
            return Process.Start(info) ?? throw new InvalidOperationException("无法启动 Moonlight。请检查程序包是否完整。");
        }
        catch (Exception error) when (error is Win32Exception or IOException or UnauthorizedAccessException)
        {
            throw new InvalidOperationException($"启动 Moonlight 失败。请检查解压目录和用户目录的访问权限。{error.Message}", error);
        }
    }
}
