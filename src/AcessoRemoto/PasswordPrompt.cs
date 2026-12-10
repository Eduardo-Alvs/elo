using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;

namespace AcessoRemoto;

/// <summary>Janela pequena que pede a senha do pacote .elo (com confirmação ao criar).</summary>
public static class PasswordPrompt
{
    /// <summary>
    /// A senha digitada; "" se escolheu o botão <paramref name="skipText"/> (seguir sem senhas);
    /// null se cancelou (fechar, Esc ou Cancelar).
    /// </summary>
    public static string? Ask(Window owner, string title, string message, bool confirm, string okText, string skipText)
    {
        string? result = null;
        var res = Application.Current.Resources;
        var w = new Window
        {
            Owner = owner, Title = title, Width = 500, SizeToContent = SizeToContent.Height,
            WindowStartupLocation = WindowStartupLocation.CenterOwner, ResizeMode = ResizeMode.NoResize,
            WindowStyle = WindowStyle.ToolWindow, ShowInTaskbar = false,
            Background = (Brush)res["SurfaceBrush"],
            // Nos testes automáticos (--no-activate) não rouba o foco de quem está usando o computador.
            ShowActivated = !Environment.GetCommandLineArgs().Contains("--no-activate"),
        };

        var panel = new StackPanel { Margin = new Thickness(22, 18, 22, 20) };
        panel.Children.Add(new TextBlock { Text = title, FontSize = 16, FontWeight = FontWeights.SemiBold, Foreground = (Brush)res["TextBrush"] });
        panel.Children.Add(new TextBlock
        {
            Text = message, TextWrapping = TextWrapping.Wrap, FontSize = 12.5, Margin = new Thickness(0, 6, 0, 14),
            Foreground = (Brush)res["TextDimBrush"],
        });

        PasswordBox Box(string label)
        {
            panel.Children.Add(new TextBlock { Text = label, Style = (Style)res["Label"] });
            var b = new PasswordBox { Style = (Style)res["PasswordInput"], Height = 38, Margin = new Thickness(0, 0, 0, 10) };
            panel.Children.Add(b);
            return b;
        }

        var first = Box("SENHA DO PACOTE");
        var second = confirm ? Box("REPITA A SENHA") : null;
        var error = new TextBlock { Foreground = (Brush)res["DangerBrush"], FontSize = 12, TextWrapping = TextWrapping.Wrap, Visibility = Visibility.Collapsed };
        panel.Children.Add(error);

        var buttons = new Grid { Margin = new Thickness(0, 10, 0, 0) };
        foreach (var width in new[] { 1.0, 0, 1.7, 0, 1.4 })
            buttons.ColumnDefinitions.Add(width == 0 ? new ColumnDefinition { Width = new GridLength(8) }
                                                     : new ColumnDefinition { Width = new GridLength(width, GridUnitType.Star) });
        var cancel = new Button { Style = (Style)res["GhostButton"], Content = "Cancelar", Padding = new Thickness(8) };
        var skip = new Button { Style = (Style)res["GhostButton"], Content = skipText, Padding = new Thickness(8) };
        Grid.SetColumn(skip, 2);
        buttons.Children.Add(skip);
        var ok = new Button
        {
            Style = (Style)res["BigButton"], Content = okText, Height = 36, FontSize = 13,
            Background = (Brush)res["AccentBrush"], IsDefault = true,
        };
        Grid.SetColumn(ok, 4);
        buttons.Children.Add(cancel);
        buttons.Children.Add(ok);
        panel.Children.Add(buttons);
        w.Content = panel;

        void Accept()
        {
            if (first.Password.Length < 4) { Show("Use pelo menos 4 caracteres."); return; }
            if (second != null && second.Password != first.Password) { Show("As senhas não são iguais."); return; }
            result = first.Password;
            w.DialogResult = true;
        }
        void Show(string text) { error.Text = text; error.Visibility = Visibility.Visible; }

        ok.Click += (_, _) => Accept();
        cancel.Click += (_, _) => w.DialogResult = false;
        skip.Click += (_, _) => { result = ""; w.DialogResult = true; };
        System.Windows.Automation.AutomationProperties.SetAutomationId(cancel, "PromptCancel");
        System.Windows.Automation.AutomationProperties.SetAutomationId(skip, "PromptSkip");
        w.PreviewKeyDown += (_, e) => { if (e.Key == Key.Escape) w.DialogResult = false; };
        w.Loaded += (_, _) => { if (w.ShowActivated) first.Focus(); };
        System.Windows.Automation.AutomationProperties.SetAutomationId(first, "PromptPassword");
        System.Windows.Automation.AutomationProperties.SetAutomationId(ok, "PromptOk");
        w.ShowDialog();
        return result;
    }
}
