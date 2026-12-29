using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using RemotePC;
using RemotePC.UI;
using RemotePC.Host;
using RemotePC.Preview;

class Program
{
    static void Draw(Window w,string name)
    {
        w.UpdateLayout();
        var body=(FrameworkElement)w.Content;
        var bmp=new RenderTargetBitmap((int)body.ActualWidth,(int)body.ActualHeight,96,96,PixelFormats.Pbgra32);
        bmp.Render(body);
        var enc=new PngBitmapEncoder();
        enc.Frames.Add(BitmapFrame.Create(bmp));
        using var file=File.Create(Path.Combine(AppContext.BaseDirectory,name+".png"));
        enc.Save(file);
        Console.WriteLine($"PASS  Render {name} {body.ActualWidth}x{body.ActualHeight}");
    }

    static void Pump(int ms)
    {
        var frame=new DispatcherFrame();
        var timer=new DispatcherTimer {Interval=TimeSpan.FromMilliseconds(ms)};
        timer.Tick+=(_,_)=>{timer.Stop();frame.Continue=false;};
        timer.Start();Dispatcher.PushFrame(frame);
    }

    [STAThread]
    static int Main()
    {

        var app=new App();
        app.InitializeComponent();
        SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext(Dispatcher.CurrentDispatcher));
        var fresh=new Preferences();
        var empty=ComputerBook.Migrate(fresh);
        if(fresh.RemoteAddress!="" || empty.Computers.Count!=0 || empty.Selected!="")
            throw new InvalidOperationException("A fresh profile must not target a computer.");
        Console.WriteLine("PASS  First launch has no preconfigured host");
        var initial=new Preferences { RemoteAddress="192.168.1.10" };
        var book=ComputerBook.Migrate(initial);
        book.Put(new("192.168.1.55","工作室电脑","3840 × 2160",120,100,"HEVC",true,true));
        var win=new MainWindow(initial,book:book){WindowStartupLocation=WindowStartupLocation.Manual,Left=-6000,Top=0,ShowInTaskbar=false,ShowActivated=false};
        win.Show();
        Pump(450);
        win.Resolution.Text="2560 × 1440";
        win.ComputerList.SelectedIndex=1;
        if(win.RemoteIp.Text!="192.168.1.55" || win.Resolution.Text!="3840 × 2160" || win.Fps.Text!="120 FPS")
            throw new InvalidOperationException("Host-specific selection failed.");
        var editor=new Computers(book,win.RemoteIp.Text,(string[])win.Resolution.ItemsSource){Left=-6000,Top=0,WindowStartupLocation=WindowStartupLocation.Manual,ShowInTaskbar=false,ShowActivated=false};
        editor.Show();Pump(200);Draw(editor,"computers");editor.Close();
        win.ComputerList.SelectedIndex=0;
        if(win.Resolution.Text!="2560 × 1440" || win.Fps.Text!="60 FPS") throw new InvalidOperationException("Lost first host mode.");
        var restored=System.Text.Json.JsonSerializer.Deserialize<ComputerBook>(System.Text.Json.JsonSerializer.Serialize(book))!;
        if(restored.Computers.Count!=2 || restored.Find("192.168.1.55")?.Fps!=120) throw new InvalidOperationException("Persistence failed.");
        var added=ComputerProfile.From("192.168.1.20",new()) with {Name="测试电脑",Resolution="3840 × 2160"};
        restored.Apply(null,added,restored.Selected);
        restored.Apply(added.Address,added with {Address="192.168.1.22",Resolution="1920 × 1080"},restored.Selected);
        if(restored.Find(added.Address)!=null || restored.Find("192.168.1.22")?.Resolution!="1920 × 1080") throw new InvalidOperationException("Editing failed.");
        restored.Apply(restored.Selected,null,restored.Selected);
        if(restored.Computers.Count!=2 || restored.Find(restored.Selected)==null) throw new InvalidOperationException("Removal failed.");
        Console.WriteLine("PASS  Multiple PCs and independent stream settings");
        foreach(var pair in new[]{("ConnectTab","home"),("HostTab","host"),("HelpTab","help"),("ConnectTab","small")})
        {
            if(pair.Item2=="small"){win.Width=980;win.Height=684;}
            ((RadioButton)win.FindName(pair.Item1)).IsChecked=true;
            Pump(pair.Item2=="host" ? 900 : 200);
            Draw(win,pair.Item2);
        }
        if (win.FindName("PreviewCode") != null)
            throw new InvalidOperationException("Separate preview code prompt is still present.");
        var toggle=(CheckBox)win.FindName("KeepResolution");
        if(toggle.IsChecked!=false || !toggle.IsVisible || MainWindow.ParseResolution("1920 × 1080")!=(1920,1080))
            throw new InvalidOperationException("Missing display hold control or resolution parser.");
        var prefs=new Preferences { RemoteAddress="192.168.1.10", HoldDisplayHosts = { "192.168.1.10" } };
        var held=new MainWindow(prefs,book:ComputerBook.Migrate(prefs)){WindowStartupLocation=WindowStartupLocation.Manual,Left=-6000,Top=0,ShowInTaskbar=false,ShowActivated=false};
        held.Show();
        Pump(180);
        var perHost=(CheckBox)held.FindName("KeepResolution");
        if (perHost.IsChecked!=true) throw new InvalidOperationException("Missing saved host preference.");
        Draw(held,"hold");
        ((TextBox)held.FindName("RemoteIp")).Text="192.168.1.11";
        if (perHost.IsChecked!=false) throw new InvalidOperationException("Leaked display hold into unrelated host.");
        var widget=new Widget(win,"192.168.1.10"){Left=-6000,ShowActivated=false};
        widget.Show();
        var monitor=new HardwareMonitor();
        var data=monitor.ReadAsync(default).GetAwaiter().GetResult();
        widget.UpdateStats(data);
        var artwork=(ImageBrush)((Border)win.FindName("Artwork")).Background;
        var caption=MainWindow.PreviewCaption("3840 × 2160");
        if (!caption.Contains("主屏 3840 × 2160") || !caption.Contains("预览最高 2 FPS")
            || MainWindow.PreviewCaption("3840x2160")!=caption || !MainWindow.PreviewCaption("").Contains("尺寸未知"))
            throw new InvalidOperationException("Preview caption does not distinguish the reported screen size from streaming settings.");
        widget.UpdateFrame(artwork.ImageSource,caption);
        Pump(160);
        Draw(widget,"widget");
        monitor.Dispose();
        // Discard the offscreen windows on process exit without running the settings-save handler.
        return 0;
    }
}
