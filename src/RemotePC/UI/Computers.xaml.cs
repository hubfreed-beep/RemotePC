using RemotePC.Preview;
using System.Windows;

namespace RemotePC.UI;

public partial class Computers : Window
{
    readonly ComputerBook book;
    internal string? Removed {get;private set;}
    internal ComputerProfile? Result {get;private set;}
    ComputerProfile? Current=>Hosts.SelectedItem as ComputerProfile;
    internal Computers(ComputerBook data,string selected,string[] modes)
    {
        InitializeComponent();
        book=data;
        Mode.ItemsSource=modes;
        Hosts.ItemsSource=book.Computers;
        Hosts.SelectedItem=book.Find(selected);
        if(Current==null) Fill();
    }
    void Pick(object s,RoutedEventArgs e)=>Fill();
    void Fill()
    {
        var item=Current;
        Heading.Text=item==null?"添加电脑":"编辑电脑";
        Alias.Text=item?.Name??"";
        Ip.Text=item?.Address??"";
        Mode.Text=item?.Resolution??"1920 × 1080";
        Remove.IsEnabled=item!=null;
        Note.Text="支持输入自定义尺寸。选择电脑后，还可在首页调整帧率和码率。";
    }
    void Add(object s,RoutedEventArgs e){Hosts.SelectedIndex=-1;Fill();Alias.Focus();}
    async void Check(object s,RoutedEventArgs e)
    {
        try
        {
            var ip=Addresses.Parse(Ip.Text);
            Note.Text="正在检查 Sunshine…";
            var ok=await MainWindow.Reachable(ip,default);
            if(Ip.Text.Trim()==ip.ToString()) Note.Text=ok?"Sunshine 端口可达。":"端口未响应，请检查网络与 Sunshine。";
        }
        catch(Exception ex){Note.Text=ex.Message;}
    }
    void Apply(object s,RoutedEventArgs e)
    {
        try
        {
            string ip=Addresses.Parse(Ip.Text).ToString();
            var (w,h)=MainWindow.ParseResolution(Mode.Text);
            if(ip!=Current?.Address && book.Find(ip)!=null){Note.Text="这个 IP 已保存，请选择左侧已有电脑。";return;}
            Result=(Current??ComputerProfile.From(ip,new())) with {Name=Alias.Text.Trim(),Address=ip,Resolution=$"{w} × {h}"};
            if(Current?.Address!=ip) Removed=Current?.Address;
            DialogResult=true;
        }
        catch(ArgumentException ex){ Note.Text=ex.Message; }
    }
    void Delete(object s,RoutedEventArgs e)
    {
        if(Current is not {} pc || MessageBox.Show(this,$"从列表移除 {pc.Address} 和画质设置？Moonlight 配对将保留。",
            "移除电脑",MessageBoxButton.OKCancel,MessageBoxImage.Question)!=MessageBoxResult.OK) return;
        Removed=pc.Address;
        DialogResult=true;
    }
}
