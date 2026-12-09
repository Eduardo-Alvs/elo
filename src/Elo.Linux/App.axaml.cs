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
            desktop.MainWindow = importer ? new ImporterWindow() : new MainWindow();
        }
        base.OnFrameworkInitializationCompleted();
    }
}
