using System.Windows;
using System.Windows.Threading;

namespace AcessoRemoto;

public partial class App : Application
{
    protected override void OnStartup(StartupEventArgs e)
    {
        DispatcherUnhandledException += OnUnhandled;
        base.OnStartup(e);
    }

    private static void OnUnhandled(object sender, DispatcherUnhandledExceptionEventArgs e)
    {
        MessageBox.Show(e.Exception.Message, "Acesso Remoto", MessageBoxButton.OK, MessageBoxImage.Error);
        e.Handled = true;
    }
}
