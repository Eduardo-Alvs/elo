using Avalonia;
using Avalonia.Headless;
using Avalonia.Media;
using Avalonia.Threading;

namespace AcessoRemoto;

internal static class Program
{
    private const string Inter = "avares://Avalonia.Fonts.Inter/Assets#Inter";

    [STAThread]
    public static int Main(string[] args)
    {
        int from = Array.IndexOf(args, "--scan-from");
        if (from >= 0 && from + 1 < args.Length) AcessoRemoto.Services.LocalScan.RootOverride = args[from + 1];

        int i = Array.IndexOf(args, "--screenshot");
        if (i >= 0 && i + 1 < args.Length) return Screenshot(args[i + 1], args);

        return Build().UsePlatformDetect().StartWithClassicDesktopLifetime(args);
    }

    private static AppBuilder Build() => AppBuilder.Configure<App>()
        .WithInterFont()
        .With(new FontManagerOptions { DefaultFamilyName = Inter })
        .LogToTrace();

    /// <summary>
    /// Desenha a janela fora da tela e salva um PNG (para documentação e testes, sem abrir janela).
    /// Opções: --demo-id &lt;id&gt;  --view lista|grandes|pequenos
    /// </summary>
    private static int Screenshot(string file, string[] args)
    {
        Build().UseSkia().UseHeadless(new AvaloniaHeadlessPlatformOptions { UseHeadlessDrawing = false })
               .SetupWithoutStarting();

        string? Arg(string name)
        {
            int k = Array.IndexOf(args, name);
            return k >= 0 && k + 1 < args.Length ? args[k + 1] : null;
        }

        if (args.Contains("--importar")) return ScreenshotImporter(file, Arg("--page"), Arg("--assign"));

        var window = new MainWindow();
        if (Arg("--view") is { } view) window.SetViewModeForCapture(view);
        window.Show();
        if (Arg("--demo-id") is { } id) window.FillIdForCapture(id);
        if (Arg("--tab") is { } tab) window.OpenTabForCapture(tab);
        for (int n = 0; n < 5; n++)
        {
            Dispatcher.UIThread.RunJobs();
            AvaloniaHeadlessPlatform.ForceRenderTimerTick();
        }
        var frame = window.CaptureRenderedFrame();
        frame?.Save(file);
        window.Close();
        return frame == null ? 1 : 0;
    }

    /// <summary>--importar [--page modo|clientes] [--assign "texto=Cliente;texto=Cliente"]</summary>
    private static int ScreenshotImporter(string file, string? page, string? assign)
    {
        var window = new ImporterWindow();
        window.Show();
        var scan = window.ScanAsync();
        for (int n = 0; n < 500 && !scan.IsCompleted; n++)
        {
            Dispatcher.UIThread.RunJobs();
            Thread.Sleep(10);
        }
        if (page != null) window.GoToForCapture(page);
        foreach (var pair in (assign ?? "").Split(';', StringSplitOptions.RemoveEmptyEntries))
        {
            var kv = pair.Split('=', 2);
            if (kv.Length == 2) window.AssignForCapture(kv[0], kv[1]);
        }
        for (int n = 0; n < 5; n++)
        {
            Dispatcher.UIThread.RunJobs();
            AvaloniaHeadlessPlatform.ForceRenderTimerTick();
        }
        var frame = window.CaptureRenderedFrame();
        frame?.Save(file);
        window.Close();
        return frame == null ? 1 : 0;
    }
}
