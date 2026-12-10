using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;

namespace AcessoRemoto;

/// <summary>Janela pequena que pede um nome (ex.: nova filial).</summary>
public static class TextPrompt
{
    /// <summary>O texto digitado (sem espaços nas pontas), ou null se cancelou.</summary>
    public static async Task<string?> Ask(Window owner, string title, string message, string okText, string initial = "", string watermark = "")
    {
        string? result = null;
        var panel = new StackPanel { Margin = new Thickness(24, 22) };
        panel.Children.Add(new TextBlock { Text = title, FontSize = 17, FontWeight = FontWeight.SemiBold, Margin = new Thickness(0, 0, 0, 8) });
        panel.Children.Add(new TextBlock { Text = message, TextWrapping = TextWrapping.Wrap, FontSize = 13, LineHeight = 20, Margin = new Thickness(0, 0, 0, 14) });
        var box = new TextBox { Classes = { "input" }, Text = initial, Watermark = watermark };
        panel.Children.Add(box);

        var ok = new Button { Classes = { "f", "accent" }, Content = okText, IsDefault = true };
        var cancel = new Button { Classes = { "f", "ghost" }, Content = "Cancelar" };
        panel.Children.Add(new StackPanel
        {
            Orientation = Orientation.Horizontal, Spacing = 8, HorizontalAlignment = HorizontalAlignment.Right,
            Margin = new Thickness(0, 16, 0, 0), Children = { cancel, ok },
        });

        var dialog = new Window
        {
            Title = title, Width = 420, SizeToContent = SizeToContent.Height, CanResize = false,
            WindowStartupLocation = WindowStartupLocation.CenterOwner, Content = panel,
        };
        ok.Click += (_, _) =>
        {
            var text = (box.Text ?? "").Trim();
            if (text.Length == 0) { box.Focus(); return; }
            result = text;
            dialog.Close();
        };
        cancel.Click += (_, _) => dialog.Close();
        dialog.KeyDown += (_, e) => { if (e.Key == Key.Escape) dialog.Close(); };
        dialog.Opened += (_, _) => { box.Focus(); box.SelectAll(); };
        await dialog.ShowDialog(owner);
        return result;
    }
}
