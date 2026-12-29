using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using RemotePC.Streaming;
namespace RemotePC.UI;
public partial class Guide : UserControl
{
    public Guide() { InitializeComponent(); }
    void Moonlight(object s,RoutedEventArgs e)
    {
        try { using var p=MoonlightClient.StartGui(); }
        catch(Exception ex) { MessageBox.Show(ex.Message,"RemotePC"); }
    }
    void Documentation(object s,RoutedEventArgs e)
    {
        try { using var p=Process.Start(new ProcessStartInfo("https://docs.lizardbyte.dev/projects/sunshine/latest/"){UseShellExecute=true}); }
        catch(Exception ex) { MessageBox.Show(ex.Message,"RemotePC"); }
    }
}
