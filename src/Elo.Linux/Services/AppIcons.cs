using Avalonia;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using AcessoRemoto.Models;

namespace AcessoRemoto.Services;

/// <summary>
/// Logos dos aplicativos: AnyDesk, RustDesk e TeamViewer vêm do ícone instalado pelo próprio programa
/// (tema hicolor, Flatpak ou /opt); o RDP usa o logo do Windows em vetor.
/// </summary>
public static class AppIcons
{
    private static readonly Dictionary<RemoteApp, IImage?> Cache = new();
    private static readonly string Home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);

    private static readonly Dictionary<RemoteApp, string[]> Names = new()
    {
        [RemoteApp.AnyDesk] = new[] { "anydesk", "com.anydesk.Anydesk" },
        [RemoteApp.RustDesk] = new[] { "rustdesk", "com.rustdesk.RustDesk" },
        [RemoteApp.TeamViewer] = new[] { "TeamViewer", "teamviewer" },
    };

    private static readonly string[] ExtraFiles =
    {
        "/opt/teamviewer/tv_bin/desktop/teamviewer_256.png",
        "/opt/teamviewer/tv_bin/desktop/teamviewer_128.png",
        "/usr/share/rustdesk/files/rustdesk.png",
        "/opt/anydesk/anydesk.png",
    };

    public static IImage? Get(RemoteApp app)
    {
        if (app == RemoteApp.RDP) return WindowsLogo.Value;
        lock (Cache)
        {
            if (!Cache.TryGetValue(app, out var icon)) Cache[app] = icon = Find(app);
            return icon;
        }
    }

    private static IImage? Find(RemoteApp app)
    {
        var roots = new[]
        {
            $"{Home}/.local/share/icons/hicolor", "/usr/share/icons/hicolor", "/usr/local/share/icons/hicolor",
            "/var/lib/flatpak/exports/share/icons/hicolor", $"{Home}/.local/share/flatpak/exports/share/icons/hicolor",
        };
        foreach (var size in new[] { "256x256", "512x512", "128x128", "96x96", "64x64", "48x48" })
            foreach (var root in roots)
                foreach (var name in Names[app])
                    if (Load($"{root}/{size}/apps/{name}.png") is { } icon) return icon;

        foreach (var name in Names[app])
            if (Load($"/usr/share/pixmaps/{name}.png") is { } icon) return icon;

        foreach (var file in ExtraFiles)
            if (file.Contains(app.ToString(), StringComparison.OrdinalIgnoreCase) && Load(file) is { } icon) return icon;
        return null;
    }

    private static Bitmap? Load(string file)
    {
        try { return File.Exists(file) ? new Bitmap(file) : null; }
        catch { return null; }
    }

    private static readonly Lazy<IImage> WindowsLogo = new(() =>
    {
        var group = new DrawingGroup();
        group.Children.Add(new GeometryDrawing
        {
            Brush = new LinearGradientBrush
            {
                StartPoint = new RelativePoint(0, 0, RelativeUnit.Relative),
                EndPoint = new RelativePoint(1, 1, RelativeUnit.Relative),
                GradientStops = { new GradientStop(Color.Parse("#00A2ED"), 0), new GradientStop(Color.Parse("#005FB8"), 1) },
            },
            Geometry = new RectangleGeometry(new Rect(0, 0, 100, 100)),
        });
        const double a = 25, size = 23.5, gap = 3;
        foreach (var (x, y) in new[] { (a, a), (a + size + gap, a), (a, a + size + gap), (a + size + gap, a + size + gap) })
            group.Children.Add(new GeometryDrawing { Brush = Brushes.White, Geometry = new RectangleGeometry(new Rect(x, y, size, size)) });
        return new DrawingImage(group);
    });
}
