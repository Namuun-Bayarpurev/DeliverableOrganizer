using System.Windows;
using DeliverableOrganizer.Services;
using DeliverableOrganizer.ViewModels;
using DeliverableOrganizer.Views;

namespace DeliverableOrganizer;

public partial class App : Application
{
    protected override async void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);

        // 引数があれば画面を出さずに出力して終わる
        if (e.Args.Length > 0)
        {
            Shutdown(await CommandLine.RunAsync(e.Args));
            return;
        }

        var window = new MainWindow();
        MainWindow = window;
        window.DataContext = new MainViewModel(new DialogService(), new WindowsCredentialPatStore(), new JsonSettingsStore());
        window.Show();
    }
}
