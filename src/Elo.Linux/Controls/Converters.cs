using System.Globalization;
using Avalonia;
using Avalonia.Data.Converters;
using Avalonia.Media;
using AcessoRemoto.Models;

namespace AcessoRemoto.Controls;

/// <summary>Cor do aplicativo: parâmetro "color" (texto), "gradient" (capa) ou "tint" (fundo suave).</summary>
public sealed class AppBrushConverter : IValueConverter
{
    public static readonly AppBrushConverter Instance = new();

    public object? Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
    {
        if (value is not RemoteApp app) return null;
        var prefix = app switch
        {
            RemoteApp.AnyDesk => "Any",
            RemoteApp.TeamViewer => "Tv",
            RemoteApp.RDP => "Rdp",
            _ => "Rust",
        };
        var key = (parameter as string) switch
        {
            "gradient" => prefix + "Gradient",
            "tint" => prefix + "TintBrush",
            _ => prefix + "Brush",
        };
        return Application.Current!.TryGetResource(key, null, out var brush) ? brush as IBrush : null;
    }

    public object? ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        throw new NotSupportedException();
}

/// <summary>true quando o app do acesso é o do parâmetro (ex.: "AnyDesk").</summary>
public sealed class AppIsConverter : IValueConverter
{
    public static readonly AppIsConverter Instance = new();

    public object? Convert(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        value is RemoteApp app && parameter is string name && app.ToString() == name;

    public object? ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        throw new NotSupportedException();
}
