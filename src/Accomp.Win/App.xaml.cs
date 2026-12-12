using System.Windows;
using System.Windows.Threading;

namespace Kampala.Accomp.Win;

public partial class App : Application
{
    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        DispatcherUnhandledException += OnError;
        new MainWindow(e.Args).Show();
    }

    static void OnError(object sender, DispatcherUnhandledExceptionEventArgs e)
    {
        MessageBox.Show(e.Exception.Message, "kampala-반주앱 오류", MessageBoxButton.OK, MessageBoxImage.Warning);
        e.Handled = true;
    }
}
