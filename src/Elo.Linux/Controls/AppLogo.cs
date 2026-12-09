using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using AcessoRemoto.Models;
using AcessoRemoto.Services;

namespace AcessoRemoto.Controls;

/// <summary>Logo do aplicativo num quadrado arredondado; sem o app instalado, a inicial na cor dele.</summary>
public class AppLogo : Border
{
    public static readonly StyledProperty<RemoteApp> AppProperty =
        AvaloniaProperty.Register<AppLogo, RemoteApp>(nameof(App), RemoteApp.RustDesk);

    public RemoteApp App
    {
        get => GetValue(AppProperty);
        set => SetValue(AppProperty, value);
    }

    static AppLogo()
    {
        AppProperty.Changed.AddClassHandler<AppLogo>((l, _) => l.Update());
        HeightProperty.Changed.AddClassHandler<AppLogo>((l, _) => l.Update());
    }

    public AppLogo()
    {
        ClipToBounds = true;
        RenderOptions.SetBitmapInterpolationMode(this, Avalonia.Media.Imaging.BitmapInterpolationMode.HighQuality);
        Update();
    }

    private void Update()
    {
        if (AppIcons.Get(App) is { } icon)
        {
            Background = Brushes.Transparent;
            Child = new Image { Source = icon, Stretch = Stretch.UniformToFill };
            return;
        }

        var (from, to, letter) = App switch
        {
            RemoteApp.AnyDesk => ("#FF6B5E", "#D42F27", "A"),
            RemoteApp.TeamViewer => ("#3CCBFF", "#0A7CC2", "T"),
            RemoteApp.RDP => ("#B18CFF", "#6526D6", "RDP"),
            _ => ("#5B9BFF", "#1650D8", "R"),
        };
        Background = new LinearGradientBrush
        {
            StartPoint = new RelativePoint(0, 0, RelativeUnit.Relative),
            EndPoint = new RelativePoint(1, 1, RelativeUnit.Relative),
            GradientStops = { new GradientStop(Color.Parse(from), 0), new GradientStop(Color.Parse(to), 1) },
        };
        Child = new TextBlock
        {
            Text = letter,
            Foreground = Brushes.White,
            FontWeight = FontWeight.Bold,
            FontSize = Math.Max(7, (double.IsNaN(Height) ? 32 : Height) * (letter.Length > 1 ? 0.28 : 0.42)),
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
        };
    }
}
