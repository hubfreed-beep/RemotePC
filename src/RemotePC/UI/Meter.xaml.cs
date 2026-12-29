using System.Windows.Controls;
using System.Windows.Media;
using RemotePC.Host;
namespace RemotePC.UI;

public partial class Meter : UserControl
{
    private double _fraction;
    public Meter()
    {
        InitializeComponent();
        Track.SizeChanged += (_,_)=> Fill.Width = _fraction * Track.ActualWidth;
    }

    public void Setup(string name,string glyph,Brush color)
    {
        Kind.Text = name;
        Icon.Text = glyph;
        Fill.Background = Icon.Foreground = color;
        Display(null);
    }

    public static string Percent(double? n) => n.HasValue ? $"{Math.Round(n.Value)}%" : "—";
    public static string Temp(double? t) => t.HasValue ? $"{t:0} °C" : "— °C";
    public static double? MemLoad(HardwareSnapshot? m) =>
        m?.MemoryTotalGb > 0 ? m.MemoryUsedGb*100/m.MemoryTotalGb : null;
    public static string Memory(double? used, double? total) =>
        used != null && total != null ? $"{used:0.0} / {total:0.#} GB" : "— / — GB";
    public void Display(HardwareSnapshot? m)
    {
        bool gpu = Kind.Text=="GPU", cpu = Kind.Text=="CPU";
        var percent = gpu ? m?.GpuPercent : cpu ? m?.CpuPercent : MemLoad(m);
        var temp = gpu ? m?.GpuTempC : m?.CpuTempC;
        Heat.Text = gpu || cpu ? Temp(temp) : "RAM";
        if (m != null && (gpu || cpu)) Heat.ToolTip = temp == null
            ? "未读到温度。可在主机运行 LibreHardwareMonitor 或 HWiNFO。"
            : $"主机传感器   {m.TemperatureSource}";
        Value.Text = percent?.ToString("0") ?? "—";
        _fraction = Math.Clamp((percent ?? 0)/100,0,1);
        Fill.Width = _fraction * Track.ActualWidth;
        Description.Text = m==null ? (gpu ? "显卡使用率" : cpu ? "处理器使用率" : "物理内存用量") :
            gpu ? m.GpuName : cpu ? m.CpuName : Memory(m.MemoryUsedGb,m.MemoryTotalGb);
        ToolTip = m==null ? null : gpu ? $"{m.GpuName}\n显存  {Memory(m.VramUsedGb,m.VramTotalGb)}\n视频编码  {Percent(m.EncoderPercent)}" : Description.Text;
    }
}
