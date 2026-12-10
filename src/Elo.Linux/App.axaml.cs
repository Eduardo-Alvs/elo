using Avalonia;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Markup.Xaml;

namespace AcessoRemoto;

public partial class App : Application
{
    public override void Initialize() => AvaloniaXamlLoader.Load(this);

    public override void OnFrameworkInitializationCompleted()
    {
        if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
        {
            var args = desktop.Args ?? Array.Empty<string>();
            bool importer = args.Contains("--importar") && !args.Contains("--app");
            if (importer) desktop.MainWindow = new ImporterWindow();
            else
            {
                var main = new MainWindow();
                desktop.MainWindow = main;
                // elo lista.elo (ou .csv): importa ao abrir.
                var file = args.FirstOrDefault(a => (a.EndsWith(".elo", StringComparison.OrdinalIgnoreCase) ||
                                                     a.EndsWith(".csv", StringComparison.OrdinalIgnoreCase)) && System.IO.File.Exists(a));
                if (file != null) main.Opened += (_, _) => main.ImportFile(file);
            }
        }
        base.OnFrameworkInitializationCompleted();
    }
}
