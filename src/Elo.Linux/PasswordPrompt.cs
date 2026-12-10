using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;

namespace AcessoRemoto;

/// <summary>Janela pequena que pede a senha do pacote .elo (com confirmação ao criar).</summary>
public static class PasswordPrompt
{
    /// <summary>
    /// A senha digitada; "" se escolheu o botão <paramref name="skipText"/> (seguir sem senhas);
    /// null se cancelou (fechar, Esc ou Cancelar).
    /// </summary>
    public static async Task<string?> Ask(Window owner, string title, string message, bool confirm, string okText, string skipText)
    {
        string? result = null;
        var panel = new StackPanel { Margin = new Thickness(24, 22) };
        panel.Children.Add(new TextBlock { Text = title, FontSize = 17, FontWeight = FontWeight.SemiBold, Margin = new Thickness(0, 0, 0, 8) });
        panel.Children.Add(new TextBlock { Text = message, TextWrapping = TextWrapping.Wrap, FontSize = 13, LineHeight = 20, Margin = new Thickness(0, 0, 0, 14) });

        TextBox Box(string watermark)
        {
            var b = new TextBox { Classes = { "input" }, PasswordChar = '•', Watermark = watermark, Margin = new Thickness(0, 0, 0, 10) };
            panel.Children.Add(b);
            return b;
        }

        var first = Box("Senha do pacote");
        var second = confirm ? Box("Repita a senha") : null;
        var error = new TextBlock { FontSize = 12, TextWrapping = TextWrapping.Wrap, IsVisible = false, Foreground = new SolidColorBrush(Color.Parse("#F87171")) };
        panel.Children.Add(error);

        var ok = new Button { Classes = { "f", "accent" }, Content = okText, IsDefault = true };
        var cancel = new Button { Classes = { "f", "ghost" }, Content = "Cancelar" };
        var skip = new Button { Classes = { "f", "ghost" }, Content = skipText };
        panel.Children.Add(new StackPanel
        {
            Orientation = Orientation.Horizontal, Spacing = 8, HorizontalAlignment = HorizontalAlignment.Right,
            Margin = new Thickness(0, 12, 0, 0), Children = { cancel, skip, ok },
        });

        var dialog = new Window
        {
            Title = title, Width = 460, SizeToContent = SizeToContent.Height, CanResize = false,
            WindowStartupLocation = WindowStartupLocation.CenterOwner, Content = panel,
        };

        ok.Click += (_, _) =>
        {
            var text = first.Text ?? "";
            if (text.Length < 4) { error.Text = "Use pelo menos 4 caracteres."; error.IsVisible = true; return; }
            if (second != null && second.Text != text) { error.Text = "As senhas não são iguais."; error.IsVisible = true; return; }
            result = text;
            dialog.Close();
        };
        cancel.Click += (_, _) => dialog.Close();
        skip.Click += (_, _) => { result = ""; dialog.Close(); };
        dialog.KeyDown += (_, e) => { if (e.Key == Key.Escape) dialog.Close(); };
        dialog.Opened += (_, _) => first.Focus();
        await dialog.ShowDialog(owner);
        return result;
    }
}
