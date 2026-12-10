using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;

namespace AcessoRemoto;

/// <summary>Janela pequena que pede um nome (ex.: nova filial).</summary>
public static class TextPrompt
{
    /// <summary>O texto digitado (sem espaços nas pontas), ou null se cancelou.</summary>
    public static string? Ask(Window owner, string title, string message, string okText, string initial = "", string watermark = "")
    {
        string? result = null;
        var res = Application.Current.Resources;
        var w = new Window
        {
            Owner = owner, Title = title, Width = 400, SizeToContent = SizeToContent.Height,
            WindowStartupLocation = WindowStartupLocation.CenterOwner, ResizeMode = ResizeMode.NoResize,
            WindowStyle = WindowStyle.ToolWindow, ShowInTaskbar = false, Background = (Brush)res["SurfaceBrush"],
            ShowActivated = !Environment.GetCommandLineArgs().Contains("--no-activate"),
        };
        var panel = new StackPanel { Margin = new Thickness(22, 18, 22, 20) };
        panel.Children.Add(new TextBlock { Text = title, FontSize = 16, FontWeight = FontWeights.SemiBold, Foreground = (Brush)res["TextBrush"] });
        panel.Children.Add(new TextBlock
        {
            Text = message, TextWrapping = TextWrapping.Wrap, FontSize = 12.5, Margin = new Thickness(0, 6, 0, 14),
            Foreground = (Brush)res["TextDimBrush"],
        });
        var box = new TextBox { Style = (Style)res["Input"], Height = 38, FontSize = 13.5, Text = initial, Tag = watermark };
        System.Windows.Automation.AutomationProperties.SetAutomationId(box, "PromptText");
        panel.Children.Add(box);

        var buttons = new Grid { Margin = new Thickness(0, 16, 0, 0) };
        buttons.ColumnDefinitions.Add(new ColumnDefinition());
        buttons.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(8) });
        buttons.ColumnDefinitions.Add(new ColumnDefinition());
        var cancel = new Button { Style = (Style)res["GhostButton"], Content = "Cancelar", Padding = new Thickness(8) };
        var ok = new Button { Style = (Style)res["BigButton"], Content = okText, Height = 36, FontSize = 13,
                              Background = (Brush)res["AccentBrush"], IsDefault = true };
        System.Windows.Automation.AutomationProperties.SetAutomationId(ok, "PromptOk");
        Grid.SetColumn(ok, 2);
        buttons.Children.Add(cancel);
        buttons.Children.Add(ok);
        panel.Children.Add(buttons);
        w.Content = panel;

        ok.Click += (_, _) =>
        {
            if (box.Text.Trim().Length == 0) { box.Focus(); return; }
            result = box.Text.Trim();
            w.DialogResult = true;
        };
        cancel.Click += (_, _) => w.DialogResult = false;
        w.PreviewKeyDown += (_, e) => { if (e.Key == Key.Escape) w.DialogResult = false; };
        w.Loaded += (_, _) => { if (w.ShowActivated) { box.Focus(); box.SelectAll(); } };
        w.ShowDialog();
        return result;
    }
}
