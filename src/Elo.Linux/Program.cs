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

        var window = new MainWindow();
        if (Arg("--view") is { } view) window.SetViewModeForCapture(view);
        window.Show();
        if (Arg("--demo-id") is { } id) window.FillIdForCapture(id);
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
