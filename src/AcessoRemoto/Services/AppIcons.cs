using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using AcessoRemoto.Models;

namespace AcessoRemoto.Services;

/// <summary>
/// Logos dos aplicativos de acesso remoto. AnyDesk, RustDesk e TeamViewer: o ícone oficial é lido do
/// próprio executável instalado (nada de terceiros é distribuído com o Elo). RDP: logo do Windows em vetor.
/// </summary>
public static class AppIcons
{
    private static readonly Dictionary<RemoteApp, ImageSource?> Cache = new();

    /// <summary>Disparado quando um ícone muda (ex.: o usuário apontou outro executável).</summary>
    public static event Action? Changed;

    public static ImageSource? Get(RemoteApp app)
    {
        if (app == RemoteApp.RDP) return WindowsLogo.Value;
        lock (Cache)
        {
            if (!Cache.TryGetValue(app, out var icon))
                Cache[app] = icon = Extract(RemoteLauncher.Detect(app));
            return icon;
        }
    }

    /// <summary>Usa o executável informado para o ícone do aplicativo.</summary>
    public static void SetPath(RemoteApp app, string? path)
    {
        if (app == RemoteApp.RDP) return;
        var icon = Extract(path) ?? Extract(RemoteLauncher.Detect(app));
        lock (Cache)
        {
            if (Cache.TryGetValue(app, out var old) && ReferenceEquals(old, icon)) return;
            Cache[app] = icon;
        }
        Changed?.Invoke();
    }

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern uint PrivateExtractIcons(string file, int index, int cx, int cy, IntPtr[] icons,
                                                   uint[] ids, uint count, uint flags);

    [DllImport("user32.dll")]
    private static extern bool DestroyIcon(IntPtr icon);

    private static ImageSource? Extract(string? exe)
    {
        if (string.IsNullOrEmpty(exe) || !File.Exists(exe)) return null;
        var handles = new IntPtr[1];
        try
        {
            if (PrivateExtractIcons(exe, 0, 256, 256, handles, new uint[1], 1, 0) == 0 || handles[0] == IntPtr.Zero)
                return null;
            var source = Imaging.CreateBitmapSourceFromHIcon(handles[0], Int32Rect.Empty, BitmapSizeOptions.FromEmptyOptions());
            source.Freeze();
            return source;
        }
        catch { return null; }
        finally
        {
            if (handles[0] != IntPtr.Zero) DestroyIcon(handles[0]);
        }
    }

    /// <summary>Quatro janelas brancas sobre o azul do Windows.</summary>
    private static readonly Lazy<ImageSource> WindowsLogo = new(() =>
    {
        var group = new DrawingGroup();
        var background = new LinearGradientBrush(Color.FromRgb(0x00, 0xA2, 0xED), Color.FromRgb(0x00, 0x5F, 0xB8), 45);
        group.Children.Add(new GeometryDrawing(background, null, new RectangleGeometry(new Rect(0, 0, 100, 100))));
        const double a = 25, size = 23.5, gap = 3;
        foreach (var (x, y) in new[] { (a, a), (a + size + gap, a), (a, a + size + gap), (a + size + gap, a + size + gap) })
            group.Children.Add(new GeometryDrawing(Brushes.White, null, new RectangleGeometry(new Rect(x, y, size, size))));
        var image = new DrawingImage(group);
        image.Freeze();
        return image;
    });
}
