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

    /// <summary>Pergunta com dois botões; devolve true se o usuário confirmar.</summary>
    public static async Task<bool> Confirm(Window owner, string title, string text, string yes, string no = "Cancelar")
    {
        bool result = false;
        var okButton = new Button { Classes = { "f", "accent" }, Content = yes };
        var cancel = new Button { Classes = { "f", "ghost" }, Content = no };
        var dialog = new Window
        {
            Title = title, Width = 480, SizeToContent = SizeToContent.Height, CanResize = false,
            WindowStartupLocation = WindowStartupLocation.CenterOwner,
            Content = new StackPanel
            {
                Margin = new Thickness(24, 22),
                Children =
                {
                    new TextBlock { Text = title, FontSize = 17, FontWeight = FontWeight.SemiBold, Margin = new Thickness(0, 0, 0, 10) },
                    new TextBlock { Text = text, TextWrapping = TextWrapping.Wrap, FontSize = 13, LineHeight = 20 },
                    new StackPanel
                    {
                        Orientation = Orientation.Horizontal, Spacing = 8, HorizontalAlignment = HorizontalAlignment.Right,
                        Margin = new Thickness(0, 18, 0, 0), Children = { cancel, okButton },
                    },
                },
            },
        };
        okButton.Click += (_, _) => { result = true; dialog.Close(); };
        cancel.Click += (_, _) => dialog.Close();
        await dialog.ShowDialog(owner);
        return result;
    }
}
