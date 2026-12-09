using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using AcessoRemoto.Models;
using AcessoRemoto.Services;

namespace AcessoRemoto;

/// <summary>Assistente de instalação: boas-vindas → apps de acesso remoto → instalação → pronto.</summary>
public partial class SetupWindow : Window
{
    private enum Page { Welcome, Apps, Progress, Done }

    private static readonly string[] StepNames = { "Boas-vindas", "Aplicativos", "Instalação", "Concluído" };

    private Page _page = Page.Welcome;
    private bool _busy;
    private bool _hasWinget;
    private readonly Dictionary<RemoteApp, CheckBox> _appChoices = new();

    public SetupWindow()
    {
        InitializeComponent();
        if (Environment.GetCommandLineArgs().Contains("--no-activate", StringComparer.OrdinalIgnoreCase))
            ShowActivated = false;
        VersionText.Text = $"versão {Installer.Version}";
        InstallPathText.Text = Installer.InstallDir;
        if (Installer.IsInstalled)
        {
            UpgradeText.Text = "O Elo já está instalado. Ele será atualizado e o seu histórico será mantido.";
            UpgradeText.Visibility = Visibility.Visible;
        }
        Loaded += async (_, _) =>
        {
            _hasWinget = await Task.Run(RemoteAppSetup.HasWinget);
            BuildApps();
        };
        BuildApps();
        ShowPage(Page.Welcome);
    }

    // ───────────── Navegação ─────────────

    private void ShowPage(Page page)
    {
        _page = page;
        PageWelcome.Visibility = page == Page.Welcome ? Visibility.Visible : Visibility.Collapsed;
        PageApps.Visibility = page == Page.Apps ? Visibility.Visible : Visibility.Collapsed;
        PageProgress.Visibility = page == Page.Progress ? Visibility.Visible : Visibility.Collapsed;
        PageDone.Visibility = page == Page.Done ? Visibility.Visible : Visibility.Collapsed;

        BackButton.Visibility = page == Page.Apps ? Visibility.Visible : Visibility.Collapsed;
        NextButton.Visibility = page == Page.Progress ? Visibility.Collapsed : Visibility.Visible;
        NextText.Text = page switch
        {
            Page.Apps => SelectedPackages().Any() ? "Instalar tudo" : "Instalar o Elo",
            Page.Done => "Concluir",
            _ => "Continuar",
        };
        BuildSteps();
    }

    private void BuildSteps()
    {
        StepsPanel.Children.Clear();
        for (int i = 0; i < StepNames.Length; i++)
        {
            bool done = i < (int)_page, current = i == (int)_page;
            var dot = new Border
            {
                Width = 22, Height = 22, CornerRadius = new CornerRadius(11),
                Background = current ? (Brush)FindResource("AccentBrush")
                           : done ? new SolidColorBrush(Color.FromArgb(0x33, 0x34, 0xD3, 0x99))
                           : (Brush)FindResource("Surface3Brush"),
                Child = new TextBlock
                {
                    Text = done ? "" : (i + 1).ToString(),
                    FontFamily = done ? (FontFamily)FindResource("Icons") : new FontFamily("Segoe UI"),
                    FontSize = done ? 10 : 11.5, FontWeight = FontWeights.SemiBold,
                    Foreground = done ? (Brush)FindResource("SuccessBrush") : current ? Brushes.White : (Brush)FindResource("TextDimBrush"),
                    HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center,
                },
            };
            var label = new TextBlock
            {
                Text = StepNames[i], Margin = new Thickness(12, 0, 0, 0), FontSize = 13.5, VerticalAlignment = VerticalAlignment.Center,
                FontWeight = current ? FontWeights.SemiBold : FontWeights.Normal,
                Foreground = (Brush)FindResource(current ? "TextBrush" : done ? "TextDimBrush" : "TextFaintBrush"),
            };
            var row = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 0, 14) };
            row.Children.Add(dot);
            row.Children.Add(label);
            StepsPanel.Children.Add(row);
        }
    }

    private async void Next_Click(object sender, RoutedEventArgs e)
    {
        switch (_page)
        {
            case Page.Welcome: ShowPage(Page.Apps); break;
            case Page.Apps: await InstallAsync(); break;
            case Page.Done:
                if (LaunchBox.IsChecked == true)
                {
                    try { Installer.LaunchInstalled(); } catch { }
                }
                Close();
                break;
        }
    }

    private void Back_Click(object sender, RoutedEventArgs e) => ShowPage(Page.Welcome);

    private void Close_Click(object sender, RoutedEventArgs e)
    {
        if (_busy)
        {
            MessageBox.Show(this, "Aguarde a instalação terminar.", "Elo", MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }
        Close();
    }

    // ───────────── Aplicativos de acesso remoto ─────────────

    private void BuildApps()
    {
        var previous = _appChoices.ToDictionary(kv => kv.Key, kv => kv.Value.IsChecked == true);
        AppsPanel.Children.Clear();
        _appChoices.Clear();

        foreach (var pkg in RemoteAppSetup.Packages)
        {
            bool installed = RemoteAppSetup.IsInstalled(pkg.App);
            FrameworkElement action;
            if (installed)
            {
                action = StatusLabel("", "Instalado", "SuccessBrush");
            }
            else if (_hasWinget)
            {
                var box = new CheckBox
                {
                    Style = (Style)FindResource("Switch"),
                    IsChecked = previous.TryGetValue(pkg.App, out var was) && was,
                    Content = new TextBlock { Text = "Instalar", FontSize = 13 },
                    VerticalAlignment = VerticalAlignment.Center,
                };
                box.Click += (_, _) => NextText.Text = SelectedPackages().Any() ? "Instalar tudo" : "Instalar o Elo";
                _appChoices[pkg.App] = box;
                action = box;
            }
            else
            {
                var link = new Button { Style = (Style)FindResource("GhostButton"), Content = "Baixar no site", Padding = new Thickness(12, 6, 12, 6) };
                link.Click += (_, _) => { try { RemoteAppSetup.OpenDownloadPage(pkg); } catch { } };
                action = link;
            }
            AppsPanel.Children.Add(AppCard(pkg.App, pkg.App.ToString(), pkg.Description, action));
        }

        AppsPanel.Children.Add(AppCard(RemoteApp.RDP, "Área de Trabalho Remota (RDP)", "Para servidores e máquinas na rede",
                                       StatusLabel("", "Já vem no Windows", "TextDimBrush")));

        WingetNote.Text = _hasWinget
            ? "Os aplicativos são instalados pelo winget, o gerenciador oficial do Windows, direto dos fabricantes."
            : "O winget não está disponível aqui; use \"Baixar no site\" para instalar os aplicativos depois.";
    }

    private Border AppCard(RemoteApp app, string name, string description, FrameworkElement action)
    {
        var (gradient, initial) = app switch
        {
            RemoteApp.AnyDesk => ("AnyGradient", "A"),
            RemoteApp.RustDesk => ("RustGradient", "R"),
            RemoteApp.TeamViewer => ("TvGradient", "T"),
            _ => ("RdpGradient", "RDP"),
        };
        var grid = new Grid();
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

        grid.Children.Add(new Border
        {
            Width = 38, Height = 38, CornerRadius = new CornerRadius(10), Background = (Brush)FindResource(gradient),
            Child = new TextBlock
            {
                Text = initial, Foreground = Brushes.White, FontWeight = FontWeights.Bold, FontSize = initial.Length > 1 ? 11 : 16,
                HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center,
            },
        });
        var text = new StackPanel { Margin = new Thickness(14, 0, 10, 0), VerticalAlignment = VerticalAlignment.Center };
        text.Children.Add(new TextBlock { Text = name, FontSize = 14, FontWeight = FontWeights.SemiBold });
        text.Children.Add(new TextBlock { Text = description, FontSize = 12, Margin = new Thickness(0, 2, 0, 0),
                                          Foreground = (Brush)FindResource("TextDimBrush") });
        Grid.SetColumn(text, 1);
        grid.Children.Add(text);
        Grid.SetColumn(action, 2);
        grid.Children.Add(action);

        return new Border
        {
            CornerRadius = new CornerRadius(12), Padding = new Thickness(12, 10, 14, 10), Margin = new Thickness(0, 0, 0, 8),
            Background = (Brush)FindResource("SurfaceBrush"), BorderBrush = (Brush)FindResource("LineBrush"),
            BorderThickness = new Thickness(1), Child = grid,
        };
    }

    private StackPanel StatusLabel(string glyph, string text, string brush)
    {
        var panel = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        panel.Children.Add(new TextBlock { Text = glyph, FontFamily = (FontFamily)FindResource("Icons"), FontSize = 11,
                                           VerticalAlignment = VerticalAlignment.Center, Foreground = (Brush)FindResource(brush) });
        panel.Children.Add(new TextBlock { Text = text, FontSize = 12.5, Margin = new Thickness(6, 0, 0, 0),
                                           Foreground = (Brush)FindResource(brush) });
        return panel;
    }

    private IEnumerable<RemoteAppSetup.Package> SelectedPackages() =>
        RemoteAppSetup.Packages.Where(p => _appChoices.TryGetValue(p.App, out var box) && box.IsChecked == true);

    // ───────────── Instalação ─────────────

    private sealed class StepRow
    {
        public required TextBlock Icon { get; init; }
        public required TextBlock Status { get; init; }
    }

    private StepRow AddProgressRow(string name)
    {
        var icon = new TextBlock { Text = "", FontFamily = (FontFamily)FindResource("Icons"), FontSize = 13, Width = 22,
                                   VerticalAlignment = VerticalAlignment.Center, Foreground = (Brush)FindResource("TextFaintBrush") };
        var status = new TextBlock { Text = "aguardando", FontSize = 12.5, VerticalAlignment = VerticalAlignment.Center,
                                     Foreground = (Brush)FindResource("TextFaintBrush") };
        var grid = new Grid { Margin = new Thickness(0, 0, 0, 12) };
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        grid.Children.Add(icon);
        var label = new TextBlock { Text = name, FontSize = 14, Margin = new Thickness(10, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center };
        Grid.SetColumn(label, 1);
        grid.Children.Add(label);
        Grid.SetColumn(status, 2);
        grid.Children.Add(status);
        ProgressPanel.Children.Add(grid);
        return new StepRow { Icon = icon, Status = status };
    }

    private void SetRow(StepRow row, string state)
    {
        (row.Icon.Text, row.Status.Text, var brush) = state switch
        {
            "working" => ("", "instalando…", "AccentBrush"),
            "ok" => ("", "concluído", "SuccessBrush"),
            _ => ("", "não foi possível", "DangerBrush"),
        };
        row.Icon.Foreground = row.Status.Foreground = (Brush)FindResource(brush);
    }

    private async Task InstallAsync()
    {
        var packages = SelectedPackages().ToList();
        bool desktop = DesktopShortcutBox.IsChecked == true;

        _busy = true;
        ShowPage(Page.Progress);
        ProgressPanel.Children.Clear();

        var eloRow = AddProgressRow("Elo");
        var rows = packages.ToDictionary(p => p, p => AddProgressRow(p.App.ToString()));

        SetRow(eloRow, "working");
        string? eloError = null;
        try { await Task.Run(() => Installer.InstallApp(desktop)); SetRow(eloRow, "ok"); }
        catch (Exception ex) { eloError = ex.Message; SetRow(eloRow, "error"); }

        var results = new List<(string Name, bool Ok)>();
        foreach (var pkg in packages)
        {
            SetRow(rows[pkg], "working");
            bool ok;
            try { ok = await RemoteAppSetup.InstallAsync(pkg); }
            catch { ok = false; }
            SetRow(rows[pkg], ok ? "ok" : "error");
            results.Add((pkg.App.ToString(), ok));
        }

        _busy = false;
        ShowDone(eloError, results);
    }

    private void ShowDone(string? eloError, List<(string Name, bool Ok)> apps)
    {
        ShowPage(Page.Done);
        DoneSummary.Children.Clear();
        if (eloError != null)
        {
            DoneTitle.Text = "Não foi possível instalar";
            DoneText.Text = $"O Elo não foi instalado: {eloError}";
            LaunchBox.IsChecked = false;
            LaunchBox.Visibility = Visibility.Collapsed;
            return;
        }

        DoneTitle.Text = "Tudo pronto!";
        DoneText.Text = "O Elo foi instalado e já está no Menu Iniciar" +
                        (DesktopShortcutBox.IsChecked == true ? " e na Área de Trabalho." : ".");
        foreach (var (name, ok) in apps)
            DoneSummary.Children.Add(StatusLabel(ok ? "" : "",
                ok ? $"{name} instalado" : $"{name} não foi instalado: tente pelo site do fabricante",
                ok ? "SuccessBrush" : "DangerBrush"));
        foreach (var child in DoneSummary.Children.OfType<FrameworkElement>())
            child.Margin = new Thickness(0, 0, 0, 6);
    }
}
