using System.Windows;
using RemotePC.Host;
using RemotePC.Preview;
namespace RemotePC;

public partial class App : Application
{
    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        try
        {
            if (e.Args is ["--enable-sunshine"] or ["--restore-sunshine"])
            {
                var result = e.Args[0]=="--enable-sunshine" ? SunshineManager.EnableAutoResolution() : SunshineManager.RestoreBackup();
                MessageBox.Show(result.Message,"RemotePC · Sunshine",MessageBoxButton.OK,
                    result.Success?MessageBoxImage.Information:MessageBoxImage.Warning);
                Shutdown(result.Success?0:1); return;
            }
            var prefs=Preferences.Load();
            var admin=HostLaunch.IsAdministrator();
            var plan=HostLaunch.Plan(e.Args,prefs,SunshineManager.IsInstalled(),admin,HostLaunch.UserId());
            var notice=plan.Notice;
            if (plan.RequestAdmin && HostLaunch.TryRestart(plan.Restore ? prefs.BindAddress : null, out notice))
            {
                Shutdown(0);
                return;
            }
            var window=new MainWindow(prefs,plan.Host,plan.Restore && admin,client:e.Args is ["--client"],
                adminHost:admin && plan.Host);
            MainWindow=window;
            window.Show();
            if (!string.IsNullOrEmpty(notice)) window.Status(notice,true);
        }
        catch(Exception ex)
        {
            MessageBox.Show(ex.GetBaseException().Message,"RemotePC",MessageBoxButton.OK,MessageBoxImage.Error);
            Shutdown(1);
        }
    }
}
