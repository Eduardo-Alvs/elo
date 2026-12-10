using System.Windows;
using System.Windows.Threading;
using AcessoRemoto.Models;
using AcessoRemoto.Services;

namespace AcessoRemoto;

public partial class App : Application
{
    protected override void OnStartup(StartupEventArgs e)
    {
        DispatcherUnhandledException += OnUnhandled;
        base.OnStartup(e);

        var args = e.Args;
        bool Has(string flag) => args.Contains(flag, StringComparer.OrdinalIgnoreCase);
        bool silent = Has("--silent");

        // Desinstalação (Configurações → Aplicativos).
        if (Has("--uninstall"))
        {
            if (!silent && MessageBox.Show(
                    "Desinstalar o Elo deste computador?\n\nSeu histórico de conexões continua guardado e volta se você instalar de novo.",
                    "Desinstalar o Elo", MessageBoxButton.YesNo, MessageBoxImage.Question) != MessageBoxResult.Yes)
            {
                Shutdown();
                return;
            }
            Installer.Uninstall();
            if (!silent) MessageBox.Show("O Elo foi removido.", "Elo", MessageBoxButton.OK, MessageBoxImage.Information);
            Shutdown();
            return;
        }

        bool forceApp = Has("--app");
        int scanFrom = Array.FindIndex(args, a => a.Equals("--scan-from", StringComparison.OrdinalIgnoreCase));
        if (scanFrom >= 0 && scanFrom + 1 < args.Length) LocalScan.RootOverride = args[scanFrom + 1];

        // Importador: "Elo-Importador*.exe" ou --importar.
        if (!forceApp && (Has("--importar") || IsImporterLaunch()))
        {
            new ImporterWindow(new StorageImportTarget(), standalone: true).Show();
            return;
        }

        // Instalador: "Elo-Setup-*.exe" ou --install.
        if (!forceApp && Installer.IsSetupLaunch(args) && !Installer.IsRunningInstalledCopy)
        {
            if (silent)
            {
                Shutdown(SilentInstall(args));
                return;
            }
            new SetupWindow().Show();
            return;
        }

        var main = new MainWindow();
        main.Show();

        // Elo.exe lista.elo (ou .csv): importa ao abrir.
        var file = args.FirstOrDefault(a => (a.EndsWith(".elo", StringComparison.OrdinalIgnoreCase) ||
                                             a.EndsWith(".csv", StringComparison.OrdinalIgnoreCase)) && System.IO.File.Exists(a));
        if (file != null)
            main.Dispatcher.BeginInvoke(() => main.ImportFile(file), System.Windows.Threading.DispatcherPriority.ApplicationIdle);
    }

    private static bool IsImporterLaunch() =>
        System.IO.Path.GetFileNameWithoutExtension(Environment.ProcessPath ?? "")
            .Contains("Importador", StringComparison.OrdinalIgnoreCase);

    /// <summary>--silent [--no-desktop] [--apps anydesk,rustdesk,teamviewer] — para instalação por TI.</summary>
    private static int SilentInstall(string[] args)
    {
        try
        {
            Installer.InstallApp(desktopShortcut: !args.Contains("--no-desktop", StringComparer.OrdinalIgnoreCase));
            int i = Array.FindIndex(args, a => a.Equals("--apps", StringComparison.OrdinalIgnoreCase));
            if (i >= 0 && i + 1 < args.Length)
            {
                foreach (var name in args[i + 1].Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
                {
                    var pkg = RemoteAppSetup.Packages.FirstOrDefault(p => p.App.ToString().Equals(name, StringComparison.OrdinalIgnoreCase));
                    if (pkg != null && !RemoteAppSetup.IsInstalled(pkg.App))
                        Task.Run(() => RemoteAppSetup.InstallAsync(pkg)).GetAwaiter().GetResult();
                }
            }
            return 0;
        }
        catch
        {
            return 1;
        }
    }

    private static void OnUnhandled(object sender, DispatcherUnhandledExceptionEventArgs e)
    {
        MessageBox.Show(e.Exception.Message, "Elo", MessageBoxButton.OK, MessageBoxImage.Error);
        e.Handled = true;
    }
}
