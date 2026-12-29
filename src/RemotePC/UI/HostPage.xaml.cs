using System.Diagnostics;
using System.Security.Cryptography;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;
using RemotePC.Host;
using RemotePC.Preview;

namespace RemotePC.UI;

public partial class HostPage : UserControl
{
    const string InstallerHash="1D7FED8BEECD5889DC7FF14CF9F42D6D38F37C3066C13C6C2A5F4E91847E0CCF";
    MainWindow _main=null!;
    Preferences _prefs=null!;
    SunshineStatus? _sun;
    HardwareMonitor? _hardware;
    System.Security.Cryptography.X509Certificates.X509Certificate2? _certificate;
    PreviewHost? _server;
    readonly DispatcherTimer _clock=new(){Interval=TimeSpan.FromSeconds(2)};
    readonly CancellationTokenSource _exit=new();
    readonly SemaphoreSlim _transition=new(1,1);
    bool _autoPending;
    public bool IsRunning=>_server!=null;
    public HostPage() { InitializeComponent(); }
    internal void Init(MainWindow parent,Preferences preferences)
    {
        _main=parent;
        _prefs=preferences;
        if (HostLaunch.IsAdministrator())
        {
            Elevate.Visibility=Visibility.Collapsed;
            Privilege.Text="管理员模式  ·  首次配对请点「输入 PIN」";
            Privilege.Foreground=(Brush)FindResource("Mint");
        }
        _clock.Tick+=(_,_)=>{
            if (IsVisible)
            {
                Display.Text=SunshineManager.CurrentDisplay();
                if (_sun!=null && _sun.IsRdp!=SunshineManager.IsRemoteSession()) _=RefreshAsync();
            }
            if (IsRunning) ShowViewer();
        };
        IsVisibleChanged+=(_,_)=>_clock.IsEnabled=IsVisible && !_exit.IsCancellationRequested;
        RefreshAddresses();
        SetEnabled();
    }
    void RestartAdmin(object s,RoutedEventArgs e)
    {
        if (IsRunning || _autoPending || _transition.CurrentCount==0) return;
        if (HostLaunch.TryRestart(null,out var notice)) _main.Close();
        else _main.Status(notice,true);
    }
    void RefreshAddresses()
    {
        if(IsRunning) return;
        var current=Interfaces.SelectedItem as string ?? _prefs.BindAddress;
        var ips=Addresses.Local();
        Interfaces.ItemsSource=ips;
        Interfaces.SelectedItem=ips.FirstOrDefault(x=>x==current)??ips.FirstOrDefault(x=>x==_prefs.RemoteAddress)??ips.FirstOrDefault(x=>x.StartsWith("192.168."))??ips.FirstOrDefault();
    }
    void ShowViewer()
    {
        Viewer.Text=IsRunning ? _server!.LastViewer!=null && Environment.TickCount64-_server.LastViewedAt<5500
            ? $"最近查看设备   {_server.LastViewer}   ·   {(_prefs.DisplaySharing ? "可调分辨率" : "只读")}"
            : $"等待客户端连接   ·   TCP {Addresses.Port}" : "停止共享或退出程序后，客户端无法获取画面。";
    }
    void SetEnabled()
    {
        State.Text=IsRunning?"共享已开启":"未开启";
        State.Foreground=(Brush)FindResource(IsRunning?"Mint":"Muted");
        Interfaces.IsEnabled=!IsRunning;
        Share.Content=IsRunning?"停止共享":"开启预览共享";
        Share.IsEnabled=IsRunning || Interfaces.SelectedItem!=null;
        _main.Hosting(IsRunning);
        Elevate.IsEnabled=!IsRunning && !_autoPending;
        ShowViewer();
    }
    internal async Task RefreshAsync()
    {
        try
        {
            RefreshAddresses();
            SetEnabled();
            _sun=await Task.Run(SunshineManager.Inspect);
            Service.Text=_sun.ServiceRunning?$"运行中  ·  {_sun.Version}":_sun.Installed?"已安装，服务未运行":"尚未安装";
            Service.Foreground=(Brush)FindResource(_sun.ServiceRunning?"Mint":"Gold");
            Session.Text=_sun.IsRdp?"Windows 远程桌面":"本地控制台";
            Display.Text=_sun.Display;
            Match.Text=_sun.AutoResolution?"已配置":"未启用";
            Match.Foreground=(Brush)FindResource(_sun.AutoResolution?"Mint":"Gold");
            Codec.Text=_sun.Installed?_sun.Encoder:"—";
            InstallOrAdmin.Content=_sun.Installed?"管理 Sunshine ↗":"安装 Sunshine";
            Pin.IsEnabled=RestartLink.IsEnabled=_sun.ServiceRunning;
            Apply.IsEnabled=_sun.Installed;
            Undo.IsEnabled=_sun.HasBackup;
            Advice.Text=_sun.Advice;
            Modes.ItemsSource=_sun.SupportedResolutions;
            Modes.SelectedItem=_sun.SupportedResolutions.FirstOrDefault(x=>x=="1920x1080")??_sun.SupportedResolutions.FirstOrDefault();
        }
        catch(Exception ex) { _main.Status("检测失败。"+ex.Message,true); }
    }
    async void Refresh(object s,RoutedEventArgs e)=>await RefreshAsync();
    void Open(string path)
    {
        try { using var p=Process.Start(new ProcessStartInfo(path){UseShellExecute=true}); }
        catch(Exception ex) { _main.Status("打开失败。"+ex.Message,true); }
    }
    void Services(object s,RoutedEventArgs e)=>Open(Path.Combine(Environment.SystemDirectory,"services.msc"));
    void Firewall(object s,RoutedEventArgs e)=>Open(Path.Combine(Environment.SystemDirectory,"WF.msc"));
    void StartupFolder(object s,RoutedEventArgs e)
    {
        Open(Environment.GetFolderPath(Environment.SpecialFolder.Startup));
        _main.Status("如需登录后共享，请手动添加 RemotePC.exe 的快捷方式，目标末尾添加空格和 --start-host。删除快捷方式即可取消。");
    }
    void EnterPin(object s,RoutedEventArgs e)=>Open($"https://localhost:{_sun?.WebPort??47990}/pin");
    void OpenTroubleshooting(object s,RoutedEventArgs e)
    {
        Open($"https://localhost:{_sun?.WebPort??47990}/troubleshooting");
        _main.Status("在 Sunshine 故障排除页面点击重启 Sunshine。请先结束串流，重启会中断当前会话。");
    }
    async void Admin(object s,RoutedEventArgs e)
    {
        if(_sun==null) await RefreshAsync();
        if(_sun==null) return;
        if(_sun.Installed){ Open($"https://localhost:{_sun.WebPort}/");return; }
        var installer=Path.Combine(AppContext.BaseDirectory,"Sunshine","Sunshine-Windows-AMD64-installer.msi");
        if(!File.Exists(installer))
        {
            Open("https://github.com/SunshineStream/Sunshine/releases/latest");
            return;
        }
        InstallOrAdmin.IsEnabled=false;
        try
        {
            using(var file=File.OpenRead(installer))
                if(Convert.ToHexString(await SHA256.HashDataAsync(file))!=InstallerHash)
                    throw new InvalidDataException("安装包校验不通过，请从官方重新下载。");
            _main.Status("请在安装向导中启用开机启动。完成后打开「管理 Sunshine」设置密码。");
            using var process=Process.Start(new ProcessStartInfo(installer){UseShellExecute=true});
            if(process!=null) await process.WaitForExitAsync(_exit.Token);
            await RefreshAsync();
        }
        catch(OperationCanceledException) { }
        catch(Exception ex) { _main.Status(ex.Message,true); }
        finally { InstallOrAdmin.IsEnabled=true; }
    }
    async void EnableResolution(object s,RoutedEventArgs e)=>await Configure(false);
    async void Restore(object s,RoutedEventArgs e)=>await Configure(true);
    async Task Configure(bool restore)
    {
        var text=restore?"将从备份还原本机 Sunshine 配置。请确保串流已结束。":
            "将备份本机 Sunshine 配置，启用分辨率匹配和断开后 3 秒恢复，保留主机刷新率及 HDR。若强制软件编码，将改为自动选择。\n\n更改后需要重启 Sunshine 服务。";
        if(MessageBox.Show(_main,text,"RemotePC · 修改本机配置",MessageBoxButton.OKCancel,MessageBoxImage.Question)!=MessageBoxResult.OK) return;
        try
        {
            Apply.IsEnabled=Undo.IsEnabled=false;
            var result=await Task.Run(()=>restore?SunshineManager.RestoreBackup():SunshineManager.EnableAutoResolution());
            if(result.NeedsElevation)
            {
                var info=new ProcessStartInfo(Environment.ProcessPath!,restore?"--restore-sunshine":"--enable-sunshine"){UseShellExecute=true,Verb="runas"};
                using var p=Process.Start(info);
                if (p!=null) await p.WaitForExitAsync(_exit.Token);
                if (p?.ExitCode==0) _main.Status("设置已保存，请重启 Sunshine 服务。");
            }
            else MessageBox.Show(_main,result.Message,"RemotePC",MessageBoxButton.OK,result.Success?MessageBoxImage.Information:MessageBoxImage.Warning);
        }
        catch(Exception ex) { _main.Status(ex.Message,true); }
        finally { await RefreshAsync(); }
    }
    async Task Start(bool allowDisplay)
    {
        if(Interfaces.SelectedItem is not string address) throw new InvalidOperationException("找不到可用的局域网或 VPN 地址。");
        var ip=Addresses.Parse(address);
        string folder=Path.GetDirectoryName((_sun??await Task.Run(SunshineManager.Inspect)).ConfigPath)!;
        var clients=new SunshineClients(Path.Combine(folder,"sunshine_state.json"));
        _certificate?.Dispose();
        try { _certificate=await Task.Run(()=>TlsIdentity.LoadServer(folder)); }
        catch (UnauthorizedAccessException)
        {
            throw new InvalidOperationException(HostLaunch.IsAdministrator()
                ? "无法读取 Sunshine 配对文件。请核对主机安装目录和文件权限。"
                : "无法读取 Sunshine 配对文件。请点「以管理员身份重启」，再手动开启共享。");
        }
        _exit.Token.ThrowIfCancellationRequested();
        _hardware??=new HardwareMonitor();
        var display=allowDisplay ? new DisplayHold(new WindowsDisplay(),()=>Environment.TickCount64) : null;
        var server=new PreviewHost(ip,_certificate,clients,_hardware,display:display);
        try { await server.StartAsync(); }
        catch { await server.DisposeAsync();throw; }
        _server=server;
        _prefs.BindAddress=address;
        _prefs.StartHosting=true;
        _prefs.PairedSharing=true;
        _prefs.DisplaySharing=allowDisplay;
        _prefs.Save();
        _main.Status(allowDisplay ? $"已在 {address} 开启预览。已配对且启用的设备可查看主屏并临时调整分辨率。"
            : "已按旧版授权开启只读预览。如需保持分辨率，请停止共享，再手动开启。");
    }
    async Task Stop()
    {
        if (_server==null) return;
        var old=_server;
        _server=null;
        try { await old.DisposeAsync(); }
        finally { _certificate?.Dispose(); _certificate=null; }
        _main.Status("本机预览共享已关闭。");
    }
    async Task Change(Func<Task> action)
    {
        _autoPending=false;
        if(!await _transition.WaitAsync(0))return;
        Elevate.IsEnabled=Share.IsEnabled=Interfaces.IsEnabled=false;
        try{ await action(); }
        catch(Exception ex)
        {
            _main.Status($"预览服务操作失败。{ex.GetBaseException().Message}",true);
            if (_main.WindowState==WindowState.Minimized) _main.WindowState=WindowState.Normal;
        }
        finally
        {
            SetEnabled();
            _transition.Release();
        }
    }
    async void ToggleHost(object s,RoutedEventArgs e)
    {
        if(IsRunning)
        {
            await Change(async ()=>{ await Stop(); _prefs.StartHosting=false; _prefs.Save(); });
        }
        else await Change(()=>Start(true));
    }
    internal async Task AutostartAsync()
    {
        if(_prefs.BindAddress==null || !_prefs.StartHosting || !_prefs.PairedSharing) return;
        _autoPending=true;
        Elevate.IsEnabled=false;
        try
        {
            for(int i=0;i<30 && _autoPending;i++)
            {
                if (Addresses.Local().Contains(_prefs.BindAddress))
                {
                    RefreshAddresses();
                    Interfaces.SelectedItem=_prefs.BindAddress;
                    await Change(()=>Start(_prefs.DisplaySharing));
                    return;
                }
                await Task.Delay(2000,_exit.Token);
            }
            if(_autoPending)
            {
                _main.WindowState=WindowState.Normal;
                _main.Status("原主机 IP 尚未就绪。请手动选择新的内网地址并开启预览。",true);
            }
        }
        catch(OperationCanceledException) { }
        catch(Exception ex) { _main.Status(ex.Message,true); }
        finally { _autoPending=false; Elevate.IsEnabled=!IsRunning; }
    }
    internal async Task ShutdownAsync()
    {
        _exit.Cancel();_clock.Stop();
        await _transition.WaitAsync();
        try{ await Stop(); }
        catch { }
        finally
        {
            _certificate?.Dispose();
            _hardware?.Dispose();
            _transition.Release();
        }
    }
}
