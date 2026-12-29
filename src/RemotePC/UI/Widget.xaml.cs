using System.Windows;
using System.Windows.Media;
using RemotePC.Host;
namespace RemotePC.UI;

public partial class Widget : Window
{
    readonly MainWindow _main;
    public Widget(MainWindow main, string address)
    {
        _main = main;
        InitializeComponent();
        Address.Text = address;
        Left = Math.Max(0,SystemParameters.WorkArea.Right-Width-22);
        Top = SystemParameters.WorkArea.Top+22;
        UpdateStats(null);
    }
    public void UpdateFrame(ImageSource? image,string note)
    {
        Mini.Source=image;
        Led.Fill=(Brush)FindResource(image==null?"Gold":"Mint");
        Note.Text=image==null ? note : "";
        SizeLabel.Text=note;
        Live.Visibility=image==null ? Visibility.Collapsed : Visibility.Visible;
    }
    public void UpdateStats(HardwareSnapshot? m)
    {
        GpuRow.Text=$"GPU    {Meter.Percent(m?.GpuPercent)}    {Meter.Temp(m?.GpuTempC)}";
        CpuRow.Text=$"CPU    {Meter.Percent(m?.CpuPercent)}    {Meter.Temp(m?.CpuTempC)}";
        RamRow.Text=$"RAM    {Meter.Memory(m?.MemoryUsedGb,m?.MemoryTotalGb)}";
        CpuName.Text=m?.CpuName;
        GpuName.Text=m?.GpuName;
        Encoding.Text=$"编码  {Meter.Percent(m?.EncoderPercent)}";
        GpuName.ToolTip=$"{m?.GpuName}\n显存  {Meter.Memory(m?.VramUsedGb,m?.VramTotalGb)}";
        CpuName.ToolTip=m?.CpuName;
    }
    void Stream(object s,RoutedEventArgs e) => _main.StartStream();
    void Pin(object s,RoutedEventArgs e) { Topmost=!Topmost; PinIcon.Foreground=(Brush)FindResource(Topmost?"Mint":"Muted"); }
    void ShowMain(object s,RoutedEventArgs e) { _main.WindowState=WindowState.Normal; _main.Activate(); }
    void Dismiss(object s,RoutedEventArgs e) => Close();
}
