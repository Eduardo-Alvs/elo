using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using AcessoRemoto.Models;
using AcessoRemoto.Services;

namespace AcessoRemoto.Controls;

/// <summary>
/// Logo de um aplicativo de acesso remoto em um quadrado arredondado.
/// Sem o aplicativo instalado, mostra a inicial sobre a cor do aplicativo.
/// </summary>
public class AppLogo : Border
{
    public static readonly DependencyProperty AppProperty = DependencyProperty.Register(
        nameof(App), typeof(RemoteApp), typeof(AppLogo),
        new PropertyMetadata(RemoteApp.RustDesk, (d, _) => ((AppLogo)d).Update()));

    public RemoteApp App
    {
        get => (RemoteApp)GetValue(AppProperty);
        set => SetValue(AppProperty, value);
    }

    public AppLogo()
    {
        SnapsToDevicePixels = true;
        RenderOptions.SetBitmapScalingMode(this, BitmapScalingMode.HighQuality);
        Loaded += (_, _) => { AppIcons.Changed += OnIconsChanged; Update(); };
        Unloaded += (_, _) => AppIcons.Changed -= OnIconsChanged;
        SizeChanged += (_, _) => { if (Child is TextBlock t) t.FontSize = LetterSize(); };
        Update();
    }

    private void OnIconsChanged() => Dispatcher.BeginInvoke(Update);

    private void Update()
    {
        var icon = AppIcons.Get(App);
        if (icon != null)
        {
            Background = new ImageBrush(icon) { Stretch = Stretch.UniformToFill };
            Child = null;
            return;
        }

        Background = TryFindResource(App switch
        {
            RemoteApp.AnyDesk => "AnyGradient",
            RemoteApp.TeamViewer => "TvGradient",
            RemoteApp.RDP => "RdpGradient",
            _ => "RustGradient",
        }) as Brush;
        Child = new TextBlock
        {
            Text = App switch { RemoteApp.AnyDesk => "A", RemoteApp.TeamViewer => "T", RemoteApp.RDP => "RDP", _ => "R" },
            Foreground = Brushes.White,
            FontWeight = FontWeights.Bold,
            FontSize = LetterSize(),
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
        };
    }

    private double LetterSize()
    {
        var size = double.IsNaN(Height) ? Math.Max(ActualHeight, 16) : Height;
        return Math.Max(7, size * (App == RemoteApp.RDP ? 0.28 : 0.42));
    }
}
