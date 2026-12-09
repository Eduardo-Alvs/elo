using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;

namespace AcessoRemoto;

/// <summary>Caixa de mensagem simples no tema do Elo.</summary>
public static class MessageWindow
{
    public static Task Show(Window owner, string title, string text)
    {
        var ok = new Button { Classes = { "f", "accent" }, Content = "OK", HorizontalAlignment = HorizontalAlignment.Right,
                              Margin = new Thickness(0, 18, 0, 0) };
        var dialog = new Window
        {
            Title = title, Width = 460, SizeToContent = SizeToContent.Height, CanResize = false,
            WindowStartupLocation = WindowStartupLocation.CenterOwner,
            Content = new StackPanel
            {
                Margin = new Thickness(24, 22),
                Children =
                {
                    new TextBlock { Text = title, FontSize = 17, FontWeight = FontWeight.SemiBold, Margin = new Thickness(0, 0, 0, 10) },
                    new TextBlock { Text = text, TextWrapping = TextWrapping.Wrap, FontSize = 13, LineHeight = 20 },
                    ok,
                },
            },
        };
        ok.Click += (_, _) => dialog.Close();
        return dialog.ShowDialog(owner);
    }
}
