using System.ComponentModel;
using System.Diagnostics;
using System.Net;
using System.Security.Principal;
using RemotePC.Preview;

namespace RemotePC.Host;

// Elevation is a host convenience. It never grants permission to start sharing.
internal readonly record struct HostLaunch(bool Host, bool RequestAdmin, bool Restore, string? Notice = null)
{
    internal static bool IsAdministrator()
    {
        using var identity = WindowsIdentity.GetCurrent();
        return new WindowsPrincipal(identity).IsInRole(WindowsBuiltInRole.Administrator);
    }

    internal static string? UserId()
    {
        using var identity = WindowsIdentity.GetCurrent();
        return identity.User?.Value;
    }

    internal static HostLaunch Plan(string[] args, Preferences prefs, bool installed, bool admin, string? userId)
    {
        // The pre-filled destination and a Sunshine installation alone do not identify a host.
        bool knownHost = prefs.PairedSharing && IPAddress.TryParse(prefs.BindAddress, out var ip)
            && ip.ToString() == prefs.BindAddress && Addresses.Private(ip) && !IPAddress.IsLoopback(ip);
        bool resume = installed && knownHost && prefs.StartHosting;
        if (args is ["--host", "--after-uac"] or ["--start-host", "--after-uac", _, _])
        {
            if (!admin) return new(true, false, false, "未获得管理员权限，已使用普通模式。");
            // Re-check the elevated user's own consent. Never resume under a different account or IP.
            if (args[0] == "--start-host" &&
                (!resume || userId == null || userId != args[2] || prefs.BindAddress != args[3]))
                return new(true, false, false, "账户、地址或授权已变化。请核对监听地址，再手动开启共享。");
            return new(true, false, args[0] == "--start-host");
        }
        return args switch
        {
            [] when installed && knownHost => new(true, !admin, false),
            ["--host"] => new(true, installed && !admin, false),
            ["--start-host"] when resume => new(true, !admin, true),
            ["--start-host"] => new(true, false, false, "未恢复共享。请检查 Sunshine、监听地址及共享授权。"),
            _ => new(false, false, false)
        };
    }

    internal static ProcessStartInfo AdminRequest(string? executable, string? restoreAddress, string? userId)
    {
        if (executable == null || !Path.IsPathFullyQualified(executable) ||
            !Path.GetFileName(executable).Equals("RemotePC.exe", StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException("请使用发布包中的 RemotePC.exe 启动。");
        var info = new ProcessStartInfo(executable)
        {
            UseShellExecute = true, Verb = "runas", WorkingDirectory = Path.GetDirectoryName(executable)!
        };
        bool restore = restoreAddress != null && userId != null;
        info.ArgumentList.Add(restore ? "--start-host" : "--host");
        info.ArgumentList.Add("--after-uac");
        if (restore)
        {
            info.ArgumentList.Add(userId!);
            info.ArgumentList.Add(restoreAddress!);
        }
        return info;
    }

    internal static bool TryRestart(string? restoreAddress, out string notice)
    {
        try
        {
            var info = AdminRequest(Environment.ProcessPath, restoreAddress, UserId());
            using var child = Process.Start(info);
            if (child == null) throw new InvalidOperationException("未能打开主机窗口。");
            notice = "";
            return true;
        }
        catch (Win32Exception e) when (e.NativeErrorCode == 1223)
        {
            notice = "已取消管理员授权。当前为普通模式，可在「主机设置」中重试。";
        }
        catch (Exception e) when (e is Win32Exception or InvalidOperationException or IOException or UnauthorizedAccessException)
        {
            notice = "管理员启动失败，已使用普通模式。" + e.Message;
        }
        return false;
    }
}
