using System.Diagnostics;
using System.Net;
using System.Net.Sockets;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using RemotePC.Host;
using RemotePC.Preview;
using RemotePC.Streaming;
using RemotePC.UI;

namespace RemotePC;

public partial class MainWindow : Window
{
    readonly Preferences _prefs;
    readonly ComputerBook _book;
    readonly bool _readOnlyBook;
    readonly bool _inMemory;
    string _active="";
    bool _switching;
    CancellationTokenSource? _preview, _connecting;
    Task _pollTask=Task.CompletedTask;
    Widget? _widget;
    HardwareSnapshot? _stats;
    bool _init, _closing, _closed;
    readonly int[] _rates=[30,60,90,120,144,165,240];
    public MainWindow(bool host=false, bool auto=false) : this(Preferences.Load(),host,auto) { }
    internal MainWindow(Preferences preferences, bool host=false, bool auto=false, bool client=false, bool adminHost=false, ComputerBook? book=null)
    {
        _prefs=preferences;
        _inMemory=book!=null;
        _prefs.HoldDisplayHosts??=[];
        try { _book=book??ComputerBook.Load(_prefs); }
        catch(Exception) { _book=ComputerBook.Migrate(_prefs); _readOnlyBook=true; }
        InitializeComponent();
        Height=Math.Min(Height,SystemParameters.WorkArea.Height-12);
        Width=Math.Min(Width,SystemParameters.WorkArea.Width-12);
        StateChanged+=(_,_)=>{
            bool large=WindowState==WindowState.Maximized;
            Root.Margin=new Thickness(large?7:0);
            MaxIcon.Text=large?"\uE923":"\uE922";
        };
        Gpu.Setup("GPU","\uE7F4",ColorOf("Mint"));
        Cpu.Setup("CPU","\uE950",ColorOf("Blue"));
        Ram.Setup("内存","\uE964",ColorOf("Gold"));
        Artwork.Background=new ImageBrush(Landscape.Draw()){Stretch=Stretch.UniformToFill};
        Resolution.ItemsSource=new[]{"1280 × 720","1366 × 768","1600 × 900","1920 × 1080","1920 × 1200","2560 × 1440","2560 × 1600","3440 × 1440","3840 × 2160"};
        Fps.ItemsSource=_rates.Select(x=>$"{x} FPS").ToArray();
        Codec.ItemsSource=new[]{"自动","H.264","HEVC","AV1"};
        SelectAddress(_book.Selected);
        if(_readOnlyBook) Status("电脑列表无法读取，已暂停写入列表。",true);
        HostPage.Init(this,_prefs);
        _init=true;
        Loaded+=async (_,_)=>{
            if(host || auto || (!client && Addresses.Local().Contains(_prefs.RemoteAddress)))
                HostTab.IsChecked=true;
            if (adminHost)
            {
                ConnectTab.IsEnabled=false;
                ConnectTab.Opacity=0.48;
                ConnectTab.ToolTip="管理员主机窗口仅用于本机设置。连接其他电脑请以普通权限启动 RemotePC.exe --client。";
                ToolTipService.SetShowOnDisabled(ConnectTab,true);
            }
            if(auto && _prefs.StartHosting && _prefs.PairedSharing)
            {
                WindowState=WindowState.Minimized;
                await HostPage.AutostartAsync();
            }
        };
        Closing+=async (_,e)=>{
            if (_closed) return;
            e.Cancel=true;
            if (_closing) return;
            if (HostPage.IsRunning && MessageBox.Show(this,"关闭后将停止本机预览共享。要保留共享，请取消并最小化窗口。\n确定退出？",
                "RemotePC",MessageBoxButton.OKCancel,MessageBoxImage.Question)!=MessageBoxResult.OK) return;
            _closing=true;
            if(ConnectTab.IsEnabled) Save();
            _connecting?.Cancel();
            EndPreview();
            IsEnabled=false;
            await Task.Yield();
            await _pollTask;
            await HostPage.ShutdownAsync();
            _closed=true;
            Close();
        };
    }
    Brush ColorOf(string name)=>(Brush)FindResource(name);
    internal void Status(string message,bool warning=false)
    {
        Tip.Text=message;
        TipIcon.Foreground=Tip.Foreground=ColorOf(warning?"Gold":"Muted");
    }
    internal void Hosting(bool enabled)
    {
        HostingButton.Visibility=enabled?Visibility.Visible:Visibility.Collapsed;
        Title=enabled?"RemotePC · 主机预览已开启":"RemotePC";
    }
    void Navigate(object sender,RoutedEventArgs e)
    {
        if (!_init) return;
        ConnectPage.Visibility=ConnectTab.IsChecked==true?Visibility.Visible:Visibility.Collapsed;
        HelpPage.Visibility=HelpTab.IsChecked==true?Visibility.Visible:Visibility.Collapsed;
        HostPage.Visibility=HostTab.IsChecked==true?Visibility.Visible:Visibility.Collapsed;
        if (HostTab.IsChecked==true)
        {
            Status("此页只设置当前电脑。请在运行游戏的那台电脑上操作。");
            _=HostPage.RefreshAsync();
        }
        else if (HelpTab.IsChecked==true) Status("仅连接自己管理或已获授权的电脑。请在可信局域网或 VPN 内使用。");
        else Status("串流中按 Ctrl + Alt + Shift + Q 断开，按 Ctrl + Alt + Shift + S 查看性能。");
    }
    void ShowHost(object s,RoutedEventArgs e)=>HostTab.IsChecked=true;
    void MinimizeApp(object s,RoutedEventArgs e)=>WindowState=WindowState.Minimized;
    void MaximizeApp(object s,RoutedEventArgs e)=>WindowState=WindowState==WindowState.Maximized?WindowState.Normal:WindowState.Maximized;
    void CloseApp(object s,RoutedEventArgs e)=>Close();
    void SetOptions(ComputerProfile p)
    {
        Resolution.Text=p.Resolution;
        Fps.SelectedIndex=_rates.Contains(p.Fps)?Array.IndexOf(_rates,p.Fps):1;
        Codec.SelectedIndex=Math.Max(0,Codec.Items.IndexOf(p.Codec));
        Bitrate.Value=p.Mbps;
        UseFullscreen.IsChecked=p.Fullscreen;
        UseHardware.IsChecked=p.HardwareDecode;
    }
    void Defaults(object s,RoutedEventArgs e)
    {
        SetOptions(ComputerProfile.From(_active,new()));
        KeepResolution.IsChecked=false;
        ToggleHold(s,e);
    }
    void LoadHold()
    {
        KeepResolution.IsChecked=_prefs.HoldDisplayHosts.Contains(RemoteIp.Text.Trim());
        ResetHoldStatus();
    }
    void ResetHoldStatus() => HoldStatus(KeepResolution.IsChecked==true ?
        (_preview==null ? "预览时生效" : "等待主机") : "仅串流时切换");
    void HoldStatus(string text,string? error=null,bool active=false)
    {
        HoldState.Text=text;
        HoldState.Foreground=ColorOf(error!=null?"Gold":active?"Mint":"Muted");
        HoldState.ToolTip=error??KeepResolution.ToolTip;
        if (error!=null) Status(error,true);
    }
    void ToggleHold(object sender,RoutedEventArgs e)
    {
        try
        {
            var ip=Addresses.Parse(RemoteIp.Text).ToString();
            if (KeepResolution.IsChecked==true)
            {
                ParseResolution(Resolution.Text);
                _prefs.HoldDisplayHosts.Add(ip);
            }
            else _prefs.HoldDisplayHosts.Remove(ip);
            ResetHoldStatus();
            Status(KeepResolution.IsChecked==true
                ? "预览期间保持所选分辨率，断开串流仍保持。停止预览时恢复原显示模式。"
                : "已取消保持。主屏将按原显示模式及 Sunshine 串流设置运行。");
            Save();
        }
        catch(ArgumentException ex) { LoadHold(); Status(ex.Message,true); }
    }
    ComputerProfile Capture(string ip)
    {
        var (w,h)=ParseResolution(Resolution.Text);
        return new(ip,_book.Find(ip)?.Name??"",$"{w} × {h}",_rates[Math.Max(0,Fps.SelectedIndex)],
            (int)Bitrate.Value,Codec.Text,UseFullscreen.IsChecked==true,UseHardware.IsChecked==true);
    }
    void RefreshList()
    {
        _switching=true;
        try {
            ComputerList.ItemsSource=_book.Computers.ToArray();
            ComputerList.SelectedItem=_book.Find(_active);
        } finally { _switching=false; }
    }
    void SelectAddress(string ip)
    {
        _switching=true;
        _active=ip;
        RemoteIp.Text=ip;
        SetOptions(_book.Find(ip)??ComputerProfile.From(ip,new()));
        LoadHold();
        RefreshList();
    }
    void RememberActive()
    {
        if (_book.Find(_active)==null) return;
        try { _book.Put(Capture(_active)); } catch(ArgumentException) { }
    }
    void PickComputer(object s,SelectionChangedEventArgs e)
    {
        if (!_init || _switching || ComputerList.SelectedItem is not ComputerProfile item) return;
        RememberActive();
        SelectAddress(item.Address);
        Save();
        Status($"已选择 {item.Address}，接入分辨率 {Resolution.Text}。");
    }
    void ManageComputers(object s,RoutedEventArgs e)
    {
        if (_readOnlyBook) { Status("请检查本地 computers.json 文件。",true); return; }
        RememberActive();
        var dialog=new Computers(_book,_active,(string[])Resolution.ItemsSource){Owner=this};
        if(dialog.ShowDialog()!=true) return;
        if(dialog.Removed is {} old) _prefs.HoldDisplayHosts.Remove(old);
        _book.Apply(dialog.Removed,dialog.Result,_active);
        SelectAddress(_book.Selected);
        Save();
    }
    void Save()
    {
        try
        {
            try {
                var ip=Addresses.Parse(RemoteIp.Text).ToString();
                _book.Put(Capture(ip));
                _book.Selected=_prefs.RemoteAddress=ip;
                RefreshList();
            } catch(ArgumentException) { }
            if(!_readOnlyBook && !_inMemory) _book.Save();
            _prefs.Resolution=Resolution.Text;
            _prefs.Fps=_rates[Math.Max(0,Fps.SelectedIndex)];
            _prefs.Mbps=(int)Bitrate.Value;
            _prefs.Codec=Codec.Text;
            _prefs.Fullscreen=UseFullscreen.IsChecked==true;
            _prefs.HardwareDecode=UseHardware.IsChecked==true;
            if(!_inMemory) _prefs.Save();
        }
        catch(Exception ex) { Status("配置保存失败。"+ex.Message,true); }
    }
    void AddressChanged(object s,RoutedEventArgs e)
    {
        if (!_init) return;
        _connecting?.Cancel();
        EndPreview();
        if (_switching) return;
        RememberActive();
        _active=RemoteIp.Text.Trim();
        SetOptions(_book.Find(_active)??ComputerProfile.From(_active,new()));
        RefreshList();
        LoadHold();
    }
    void ClearPairingWarning()
    {
        PairingWarning.Visibility=Visibility.Collapsed;
        PreviewBanner.Visibility=Visibility.Visible;
    }
    void DismissPairingWarning(object s,RoutedEventArgs e)=>ClearPairingWarning();
    void ShowPairingWarning(string title,string detail)
    {
        PairingWarningTitle.Text=title;
        PairingWarningDetail.Text=detail;
        PreviewBanner.Visibility=Visibility.Collapsed;
        PairingWarning.Visibility=Visibility.Visible;
        Status(title,true);
    }

    internal static async Task<bool> Reachable(IPAddress ip,CancellationToken ct)
    {
        using var timeout=CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeout.CancelAfter(1600);
        using var socket = new TcpClient();
        try { await socket.ConnectAsync(ip,47989,timeout.Token); return true; }
        catch (Exception ex) when (ex is SocketException or OperationCanceledException){ return false; }
    }
    async void CheckLink(object s,RoutedEventArgs e)
    {
        try
        {
            var ip=Addresses.Parse(RemoteIp.Text);
            Status($"正在检查 {ip} 的 Sunshine 服务…");
            var timer=Stopwatch.StartNew();
            var ok=await Reachable(ip,CancellationToken.None);
            if(RemoteIp.Text.Trim()!=ip.ToString()) return;
            Status(ok?$"{ip} 的串流端口可达，TCP 连接耗时 {timer.ElapsedMilliseconds} ms。":
                $"{ip} 的串流端口未响应。请检查主机 Sunshine 服务和防火墙。",!ok);
        }catch(Exception ex){ Status(ex.Message,true); }
    }
    void Pair(object s,RoutedEventArgs e)
    {
        try
        {
            var ip=Addresses.Parse(RemoteIp.Text);
            Save();
            ClearPairingWarning();
            using var pair=MoonlightClient.StartPair(ip.ToString());
            Status("请在游戏电脑打开「主机设置」→「输入 PIN」，填入 Moonlight 显示的 4 位数字。");
        }catch(Exception ex){ Status(ex.Message,true); }
    }
    void Stream(object s,RoutedEventArgs e)=>StartStream();
    internal static (int Width,int Height) ParseResolution(string text)
    {
        var mode=Regex.Match(text,@"^\s*([0-9]{3,4})\s*[xX×*]\s*([0-9]{3,4})\s*$");
        if(!mode.Success || !DisplayHold.Parse(mode.Groups[1].Value+"x"+mode.Groups[2].Value,out int w,out int h))
            throw new ArgumentException("请输入有效的偶数分辨率，例如 1920 × 1080。");
        return (w,h);
    }
    internal async void StartStream()
    {
        if (_connecting!=null) { _connecting.Cancel(); return; }
        var normal=StreamButton.Content;
        using var cts=new CancellationTokenSource();
        _connecting=cts;
        try
        {
            var ip=Addresses.Parse(RemoteIp.Text);
            var (w,h)=ParseResolution(Resolution.Text);
            Save();
            // The console can take over 30 seconds to become available after an RDP sign-in.
            const int waitSeconds=75;
            StreamButton.Content="等待主机 · 点击取消";
            Status($"正在连接 {ip}。首次开机或从远程桌面切回时，请等待 Sunshine 就绪。");
            var timer=Stopwatch.StartNew();
            while(!await Reachable(ip,cts.Token))
            {
                cts.Token.ThrowIfCancellationRequested();
                int remaining=waitSeconds-(int)timer.Elapsed.TotalSeconds;
                if(remaining<=0) throw new TimeoutException("Sunshine 未响应，请确认主机已开机、服务已启动，且防火墙允许局域网串流。");
                StreamButton.Content=$"等待主机 {remaining} 秒 · 取消";
                await Task.Delay(1200,cts.Token);
            }
            cts.Token.ThrowIfCancellationRequested();
            using var process=MoonlightClient.StartStream(ip.ToString(),w,h,_prefs.Fps,_prefs.Mbps,
                _prefs.Fullscreen,_prefs.HardwareDecode,_prefs.Codec=="自动"?"auto":_prefs.Codec);
            Status($"已启动 Moonlight  ·  {w} × {h}  /  {_prefs.Fps} FPS  /  {_prefs.Mbps} Mbps     按 Ctrl + Alt + Shift + Q 断开。");
        }
        catch(OperationCanceledException) { Status("已取消等待。"); }
        catch(Exception ex)
        {
            Status(ex.Message,true);
            if(WindowState==WindowState.Minimized) WindowState=WindowState.Normal;
        }
        finally { _connecting=null; StreamButton.Content=normal; }
    }
    void TogglePreview(object s,RoutedEventArgs e)
    {
        if (_preview!=null) { EndPreview(); Status("预览已断开。"); }
        else BeginPreview();
    }
    void OpenWidget(object s,RoutedEventArgs e)
    {
        if (_preview==null && !BeginPreview()) return;
        ClearPairingWarning();
        if(_widget==null)
        {
            _widget=new Widget(this,RemoteIp.Text.Trim());
            _widget.Closed+=(_,_)=>_widget=null;
            _widget.UpdateStats(_stats);
            _widget.UpdateFrame(Screen.Source,ScreenNote.Text);
            _widget.Show();
        }
        _widget.Activate();
    }
    bool BeginPreview()
    {
        ClearPairingWarning();
        try
        {
            var ip=Addresses.Parse(RemoteIp.Text);
            var pairing=PairedDesktop.Open(ip);
            var client=new PreviewSession(ip,pairing,_prefs.GetKey(ip.ToString()));
            var cts=_preview=new CancellationTokenSource();
            PreviewToggle.Content="停止预览";
            SetFrame(null,"正在连接…","连接中");
            Status("正在验证已配对的游戏电脑…");
            ResetHoldStatus();
            _pollTask=Poll(client,ip.ToString(),cts,_pollTask);
            return true;
        }
        catch(InvalidOperationException ex)
        {
            ShowPairingWarning("尚未找到这台电脑的桌面配对",ex.Message+" 已配对时，请核对主机 IP 和本机 Windows 用户。");
            return false;
        }
        catch(Exception ex) { Status(ex.Message,true); RemoteIp.Focus(); return false; }
    }
    async Task Poll(PreviewSession client,string ip,CancellationTokenSource source,Task previous)
    {
        var ct=source.Token;
        bool ready=false;
        long last=0;
        var session=Guid.NewGuid();
        bool releaseNeeded=false;
        long nextHold=0;
        string? lastMode=null;
        async Task Release()
        {
            if (!releaseNeeded) return;
            string? error;
            using var limit=new CancellationTokenSource(TimeSpan.FromSeconds(3));
            try { error=await client.ReleaseAsync(session,limit.Token); }
            catch(Exception) { error="无法确认主屏恢复。连接中断约 12 秒后，主机会自动尝试恢复。"; }
            releaseNeeded=false;
            if (!_closing && (_preview==source || _preview==null && RemoteIp.Text.Trim()==ip))
            {
                ResetHoldStatus();
                if (error!=null) HoldStatus("请检查主屏",error);
                else Status("已停止保持指定分辨率，主机已确认释放。");
            }
        }
        async Task UpdateDisplay(bool hasFrame,string screenSize)
        {
            if (KeepResolution.IsChecked!=true)
            {
                lastMode=null;
                nextHold=0;
                await Release();
                return;
            }
            if (!hasFrame) { HoldStatus("等待主屏"); return; }
            string mode=Resolution.Text;
            long now=Environment.TickCount64;
            if (lastMode!=null && mode!=lastMode)
            {
                // Wait for an editable resolution to settle before acting on it.
                lastMode=mode;
                nextHold=now+550;
                HoldStatus("等待应用");
                return;
            }
            lastMode=mode;
            if (now<nextHold) return;
            string? error;
            int w,h;
            try { (w,h)=ParseResolution(mode); }
            catch(ArgumentException ex)
            {
                await Release();
                if(!ct.IsCancellationRequested) HoldStatus("尺寸无效",ex.Message);
                return;
            }
            releaseNeeded=true;
            try { error=await client.HoldAsync(session,w,h,ct); }
            catch(Exception) when (!ct.IsCancellationRequested) { error="未收到分辨率确认，将重试。预览不受影响。"; }
            ct.ThrowIfCancellationRequested();
            nextHold=Environment.TickCount64+(error==null?1000:4000);
            if (KeepResolution.IsChecked!=true) { await Release(); return; }
            if (error!=null)
            {
                HoldStatus("暂未生效",error);
                return;
            }
            if (_prefs.Resolution!=mode) Save();
            bool matched=screenSize.Replace(" ","").Replace('×','x')==$"{w}x{h}";
            if (HoldState.Text=="暂未生效") Status("预览已恢复分辨率控制。停止预览时恢复原显示模式。");
            HoldStatus(matched ? $"保持 {w} × {h}" : "正在切换",active:matched);
        }
        using (client)
        using (source)
        {
            try
            {
                // Release the old session first when preview is stopped and restarted rapidly.
                await previous;
                while (!ct.IsCancellationRequested)
                {
                    try
                    {
                        var watch=Stopwatch.StartNew();
                        var (bytes,size)=await client.FrameAsync(ct);
                        ct.ThrowIfCancellationRequested();
                        var image=bytes.Length==0?null:await Task.Run(()=>Decode(bytes),ct);
                        ct.ThrowIfCancellationRequested();
                        SetFrame(image,image==null?"暂时没有画面，请检查主屏或解锁主机":PreviewCaption(size),image==null?"仅监控":"已连接",true);
                        if (!ready)
                        {
                            ready=true;
                            if(client.UsesPairing && _prefs.SavedAddress==ip) _prefs.Remember(ip,"");
                            Save();
                            Status(client.UsesPairing ? "已通过桌面配对连接预览。需要操作时请点击「连接桌面」。"
                                : "已沿用这台主机此前的预览授权。升级主机端后会自动切换到桌面配对。");
                        }
                        await UpdateDisplay(image!=null,size);
                        ct.ThrowIfCancellationRequested();
                        if (watch.ElapsedMilliseconds<500) await Task.Delay(500-(int)watch.ElapsedMilliseconds,ct);
                        if (Environment.TickCount64-last>=1000 || _stats==null)
                        {
                            var stats=await client.MonitorAsync(ct);
                            ct.ThrowIfCancellationRequested();
                            SetStats(stats);
                            last=Environment.TickCount64;
                        }
                    }
                    catch(Exception ex) when (!ct.IsCancellationRequested)
                    {
                        if(client.WrongIdentity || ex is HttpRequestException
                            { StatusCode: HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden }
                            or HttpRequestException { HttpRequestError: HttpRequestError.SecureConnectionError })
                        {
                            EndPreview();
                            ShowPairingWarning(client.WrongIdentity ? "无法确认预览主机身份" : "主机未接受当前桌面配对",
                                "请核对 IP 和系统时间，两端使用 RemotePC 1.1 或以上版本，并确认 Sunshine 中的设备已启用。");
                            break;
                        }
                        ready=false;
                        if (KeepResolution.IsChecked==true) HoldStatus("等待重连");
                        SetFrame(null,"主机暂时离线，正在重试…","重连中");
                        SetStats(null);
                        Status("请检查主机预览共享和 TCP 49365 入站权限。点击「停止预览」可取消重试。",true);
                        await Task.Delay(2500,ct);
                    }
                }
            }
            catch(Exception) when (ct.IsCancellationRequested) { }
            finally { await Release(); }
        }
    }
    static ImageSource Decode(byte[] frame)
    {
        using var stream=new MemoryStream(frame);
        var image=new BitmapImage();
        image.BeginInit();
        image.CacheOption=BitmapCacheOption.OnLoad;
        image.StreamSource=stream;
        image.DecodePixelWidth=768;
        image.EndInit();
        image.Freeze(); return image;
    }
    // X-Screen-Size describes the host's primary display. Neither the thumbnail
    // dimensions nor the requested Moonlight mode indicate the actual stream size.
    internal static string PreviewCaption(string size)
    {
        var match=Regex.Match(size,@"\A\s*([1-9][0-9]{0,4})\s*[xX×]\s*([1-9][0-9]{0,4})\s*\z");
        string display=match.Success?$"{match.Groups[1].Value} × {match.Groups[2].Value}":"尺寸未知";
        return $"主屏 {display}  ·  预览最高 2 FPS";
    }
    void SetFrame(ImageSource? frame,string note,string state,bool online=false)
    {
        Screen.Source=frame;
        ScreenPanel.Visibility=frame==null?Visibility.Collapsed:Visibility.Visible;
        Artwork.Visibility=frame==null?Visibility.Visible:Visibility.Collapsed;
        ScreenNote.Text=note;
        PreviewState.Text=state;
        StatusDot.Fill=ColorOf(online?"Mint":_preview!=null?"Gold":"Quiet");
        _widget?.UpdateFrame(frame,note);
    }
    void SetStats(HardwareSnapshot? m)
    {
        _stats=m;
        Gpu.Display(m);Cpu.Display(m);Ram.Display(m);
        Encoder.Text=$"视频编码  {Meter.Percent(m?.EncoderPercent)}     ·     显存  {(m==null?"—":Meter.Memory(m.VramUsedGb,m.VramTotalGb))}";
        _widget?.UpdateStats(m);
    }
    void EndPreview()
    {
        ClearPairingWarning();
        if (_preview!=null && !_closing) Status("预览已断开。");
        _preview?.Cancel();
        _preview=null;
        ResetHoldStatus();
        _widget?.Close();
        PreviewToggle.Content="开启预览";
        SetFrame(null,"等待主机画面","未连接");
        SetStats(null);
    }
}
