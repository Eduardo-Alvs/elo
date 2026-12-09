using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Input;
using System.Windows.Media;
using AcessoRemoto.Models;
using AcessoRemoto.Services;

namespace AcessoRemoto;

/// <summary>
/// Importador: lê as conexões já feitas no AnyDesk e no RustDesk e as traz para o Elo,
/// tudo numa aba ("Organizar") ou separadas por cliente.
/// Abre sozinho (Elo-Importador.exe / --importar) ou pelo menu do Elo.
/// </summary>
public partial class ImporterWindow : Window
{
    private enum Page { Scan, Mode, Clients, Done }

    private readonly IImportTarget _target;
    private readonly bool _standalone;
    private readonly List<string> _clients = new();
    private List<ImportItem> _items = new();
    private ICollectionView? _view;
    private RemoteApp? _appFilter;
    private Page _page = Page.Scan;

    /// <summary>Chamado depois de importar, quando aberto de dentro do Elo.</summary>
    public event Action? Imported;

    public ImporterWindow(IImportTarget target, bool standalone)
    {
        InitializeComponent();
        _target = target;
        _standalone = standalone;
        _clients.AddRange(target.Groups);
        if (Environment.GetCommandLineArgs().Contains("--no-activate", StringComparer.OrdinalIgnoreCase))
            ShowActivated = false;
        StateChanged += (_, _) =>
            ((Border)Content).Margin = WindowState == WindowState.Maximized ? new Thickness(7) : new Thickness(0);

        if (standalone)
        {
            foreach (var app in RemoteApps.ById) AppIcons.SetPath(app, RemoteLauncher.Detect(app));
        }

        ShowPage(Page.Scan);
        Loaded += async (_, _) => await ScanAsync();
    }

    // ───────────── 1. Procurar ─────────────

    private async Task ScanAsync()
    {
        LocalScan.Result result = new(new(), new());
        try
        {
            _items = await Task.Run(() => ImportSession.Scan(_target, out result));
        }
        catch (Exception ex)
        {
            ScanIntro.Text = "Não foi possível ler os dados dos aplicativos: " + ex.Message;
            ScanProgress.Visibility = Visibility.Collapsed;
            return;
        }

        ScanProgress.Visibility = Visibility.Collapsed;
        BuildSources();

        int inElo = _items.Count(i => i.InElo);
        if (_items.Count == 0)
        {
            ScanIntro.Text = "Não encontrei conexões feitas pelo AnyDesk ou pelo RustDesk neste computador, com este usuário do " +
                             (OperatingSystem.IsWindows() ? "Windows." : "sistema.");
            NextText.Text = "Fechar";
            NextButton.IsEnabled = true;
            return;
        }

        ScanIntro.Text = $"Encontrei {Plural(_items.Count, "máquina", "máquinas")} em que você já se conectou por este computador." +
                         (inElo > 0 ? $" {Plural(inElo, "já está", "já estão")} no Elo." : "");
        if (inElo > 0)
        {
            IncludeExistingText.Text = $"Incluir as {inElo} que já estão no Elo (completa nome, aba e data)";
            if (inElo == 1) IncludeExistingText.Text = "Incluir a que já está no Elo (completa nome, aba e data)";
            IncludeExistingBox.Visibility = Visibility.Visible;
        }

        _view = CollectionViewSource.GetDefaultView(_items);
        _view.Filter = o => o is ImportItem i && Eligible(i) && (_appFilter == null || i.App == _appFilter) && i.Matches(SearchBox.Text);
        ItemsList.ItemsSource = _view;
        foreach (var i in _items) i.PropertyChanged += Item_PropertyChanged;
        BuildFilters();
        BuildClientChips();
        UpdateCounts();
        NextButton.IsEnabled = true;
    }

    private void BuildSources()
    {
        SourcesPanel.Children.Clear();
        foreach (var app in new[] { RemoteApp.AnyDesk, RemoteApp.RustDesk })
        {
            var mine = _items.Where(i => i.App == app).ToList();
            string detail = mine.Count == 0
                ? "Nenhuma conexão encontrada"
                : $"{Plural(mine.Count, "máquina", "máquinas")}" +
                  $"  ·  {Plural(mine.Count(i => i.Name.Length > 0), "com nome", "com nome")}" +
                  (mine.Any(i => i.Found.LastSeen != null) ? $"  ·  última em {mine.Max(i => i.Found.LastSeen):dd/MM/yyyy}" : "");

            var grid = new Grid();
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            grid.ColumnDefinitions.Add(new ColumnDefinition());
            grid.Children.Add(new Controls.AppLogo { App = app, Width = 40, Height = 40, CornerRadius = new CornerRadius(10) });
            var text = new StackPanel { Margin = new Thickness(14, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center };
            text.Children.Add(new TextBlock { Text = app.ToString(), FontSize = 15, FontWeight = FontWeights.SemiBold });
            text.Children.Add(new TextBlock
            {
                Text = detail, FontSize = 12.5, Margin = new Thickness(0, 2, 0, 0),
                Foreground = (Brush)FindResource(mine.Count > 0 ? "TextDimBrush" : "TextFaintBrush"),
            });
            Grid.SetColumn(text, 1);
            grid.Children.Add(text);

            SourcesPanel.Children.Add(new Border
            {
                CornerRadius = new CornerRadius(12), Padding = new Thickness(16, 14, 16, 14), Margin = new Thickness(0, 0, 0, 10),
                Background = (Brush)FindResource("SurfaceBrush"), BorderBrush = (Brush)FindResource("LineBrush"),
                BorderThickness = new Thickness(1), Child = grid, Opacity = mine.Count > 0 ? 1 : 0.6,
            });
        }

        if (_items.Any(i => i.App == RemoteApp.AnyDesk) && _items.Where(i => i.App == RemoteApp.AnyDesk).All(i => i.Name.Length == 0))
        {
            SourcesPanel.Children.Add(new TextBlock
            {
                Text = "O AnyDesk guarda só os IDs, sem o nome das máquinas. Dá para dar nomes no modo \"Por cliente\" ou depois, no Elo.",
                FontSize = 12, TextWrapping = TextWrapping.Wrap, LineHeight = 17, Margin = new Thickness(2, 2, 0, 0),
                Foreground = (Brush)FindResource("TextFaintBrush"),
            });
        }
    }

    private bool Eligible(ImportItem i) => !i.InElo || IncludeExistingBox.IsChecked == true;

    private IEnumerable<ImportItem> EligibleItems => _items.Where(Eligible);

    private void IncludeExisting_Changed(object sender, RoutedEventArgs e)
    {
        if (!IsLoaded) return;
        _view?.Refresh();
        UpdateCounts();
    }

    // ───────────── Navegação ─────────────

    private void ShowPage(Page page)
    {
        _page = page;
        PageScan.Visibility = page == Page.Scan ? Visibility.Visible : Visibility.Collapsed;
        PageMode.Visibility = page == Page.Mode ? Visibility.Visible : Visibility.Collapsed;
        PageClients.Visibility = page == Page.Clients ? Visibility.Visible : Visibility.Collapsed;
        PageDone.Visibility = page == Page.Done ? Visibility.Visible : Visibility.Collapsed;
        BackButton.Visibility = page is Page.Mode or Page.Clients ? Visibility.Visible : Visibility.Collapsed;
        UnassignedBox.Visibility = page == Page.Clients ? Visibility.Visible : Visibility.Collapsed;
        UpdateCounts();
        BuildSteps();
    }

    private void UpdateCounts()
    {
        int eligible = EligibleItems.Count();
        ModeIntro.Text = $"{Plural(eligible, "máquina será importada", "máquinas serão importadas")}. " +
                         "Escolha se quer organizar agora ou depois.";

        int selected = _items.Count(i => i.Selected && Eligible(i));
        SelectedText.Text = Plural(selected, "marcada", "marcadas");
        HintText.Visibility = Visibility.Collapsed;
        var visible = _view?.Cast<ImportItem>().ToList() ?? new List<ImportItem>();
        SelectAllBox.IsChecked = visible.Count > 0 && visible.All(i => i.Selected) ? true
                               : visible.Any(i => i.Selected) ? null : false;
        EmptyText.Visibility = _page == Page.Clients && visible.Count == 0 ? Visibility.Visible : Visibility.Collapsed;

        int unassigned = EligibleItems.Count(i => !i.HasClient);
        UnassignedText.Text = $"Levar as {unassigned} sem cliente para \"{GeneralTab}\"";

        NextText.Text = _page switch
        {
            Page.Scan => _items.Count == 0 ? "Fechar" : "Continuar",
            Page.Mode => ModeClients.IsChecked == true ? "Continuar" : $"Importar {eligible}",
            Page.Clients => $"Importar {ToImport().Count}",
            _ => _standalone ? "Abrir o Elo" : "Concluir",
        };
        if (_page is Page.Mode or Page.Clients) NextButton.IsEnabled = _page == Page.Mode ? eligible > 0 : ToImport().Count > 0;
    }

    private string GeneralTab => string.IsNullOrWhiteSpace(GeneralTabBox.Text) ? ImportSession.DefaultGroup : GeneralTabBox.Text.Trim();

    private void BuildSteps()
    {
        var steps = new List<(string Name, Page Page)> { ("Procurar", Page.Scan), ("Como importar", Page.Mode) };
        if (ModeClients.IsChecked == true) steps.Add(("Por cliente", Page.Clients));
        steps.Add(("Concluído", Page.Done));

        int current = steps.FindIndex(s => s.Page == _page);
        StepsPanel.Children.Clear();
        for (int i = 0; i < steps.Count; i++)
        {
            bool done = i < current, now = i == current;
            var dot = new Border
            {
                Width = 22, Height = 22, CornerRadius = new CornerRadius(11),
                Background = now ? (Brush)FindResource("AccentBrush")
                           : done ? new SolidColorBrush(Color.FromArgb(0x33, 0x34, 0xD3, 0x99))
                           : (Brush)FindResource("Surface3Brush"),
                Child = new TextBlock
                {
                    Text = done ? "" : (i + 1).ToString(),
                    FontFamily = done ? (FontFamily)FindResource("Icons") : new FontFamily("Segoe UI"),
                    FontSize = done ? 10 : 11.5, FontWeight = FontWeights.SemiBold,
                    Foreground = done ? (Brush)FindResource("SuccessBrush") : now ? Brushes.White : (Brush)FindResource("TextDimBrush"),
                    HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center,
                },
            };
            var row = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 0, 14) };
            row.Children.Add(dot);
            row.Children.Add(new TextBlock
            {
                Text = steps[i].Name, Margin = new Thickness(12, 0, 0, 0), FontSize = 13.5, VerticalAlignment = VerticalAlignment.Center,
                FontWeight = now ? FontWeights.SemiBold : FontWeights.Normal,
                Foreground = (Brush)FindResource(now ? "TextBrush" : done ? "TextDimBrush" : "TextFaintBrush"),
            });
            StepsPanel.Children.Add(row);
        }
    }

    private void Next_Click(object sender, RoutedEventArgs e)
    {
        switch (_page)
        {
            case Page.Scan:
                if (_items.Count == 0) { Close(); return; }
                ShowPage(Page.Mode);
                break;
            case Page.Mode:
                if (ModeClients.IsChecked == true) ShowPage(Page.Clients);
                else Import(EligibleItems.Select(i => (i.Found, i.Name, (string?)GeneralTab)).ToList());
                break;
            case Page.Clients:
                Import(ToImport());
                break;
            case Page.Done:
                if (_standalone) OpenElo();
                Close();
                break;
        }
    }

    private void Back_Click(object sender, RoutedEventArgs e) =>
        ShowPage(_page == Page.Clients ? Page.Mode : Page.Scan);

    private void Mode_Changed(object sender, RoutedEventArgs e)
    {
        if (!IsLoaded) return;
        UpdateCounts();
        BuildSteps();
    }

    private void GeneralTabBox_GotFocus(object sender, RoutedEventArgs e) => ModeGeneral.IsChecked = true;

    // ───────────── 3. Por cliente ─────────────

    private List<(LocalScan.Found, string, string?)> ToImport()
    {
        bool takeUnassigned = UnassignedBox.IsChecked == true;
        return EligibleItems
            .Where(i => i.HasClient || takeUnassigned)
            .Select(i => (i.Found, i.Name, (string?)(i.Client ?? GeneralTab)))
            .ToList();
    }

    private void Item_PropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(ImportItem.Selected) or nameof(ImportItem.Client)) UpdateCounts();
    }

    private void Search_Changed(object sender, TextChangedEventArgs e)
    {
        _view?.Refresh();
        UpdateCounts();
    }

    private void BuildFilters()
    {
        FilterPanel.Children.Clear();
        foreach (var app in new RemoteApp?[] { null, RemoteApp.AnyDesk, RemoteApp.RustDesk })
        {
            int count = EligibleItems.Count(i => app == null || i.App == app);
            if (app != null && count == 0) continue;
            bool active = _appFilter == app;
            var chip = new Button
            {
                Style = (Style)FindResource("Chip"),
                Content = $"{(app?.ToString() ?? "Todos")}  {count}",
                Foreground = (Brush)FindResource(active ? "TextBrush" : "TextDimBrush"),
                Background = active ? new SolidColorBrush(Color.FromArgb(0x26, 0x7C, 0x8C, 0xFF)) : (Brush)FindResource("SurfaceBrush"),
                BorderBrush = active ? (Brush)FindResource("AccentBrush") : (Brush)FindResource("LineBrush"),
            };
            chip.Click += (_, _) => { _appFilter = app; BuildFilters(); _view?.Refresh(); UpdateCounts(); };
            FilterPanel.Children.Add(chip);
        }
    }

    private void BuildClientChips()
    {
        ClientChips.Children.Clear();
        var names = _clients
            .Concat(_items.Where(i => i.Client != null).Select(i => i.Client!))
            .Distinct(StringComparer.CurrentCultureIgnoreCase)
            .OrderBy(n => n, StringComparer.CurrentCultureIgnoreCase)
            .ToList();
        foreach (var name in names)
        {
            int n = _items.Count(i => string.Equals(i.Client, name, StringComparison.CurrentCultureIgnoreCase));
            var chip = new Button
            {
                Style = (Style)FindResource("Chip"),
                Content = n > 0 ? $"{name}  ·  {n}" : name,
                ToolTip = "Usar este cliente",
            };
            chip.Click += (_, _) =>
            {
                if (_items.Any(i => i.Selected && Eligible(i))) { ClientBox.Text = name; AssignClient(); }
                else ShowHint($"Marque as máquinas de \"{name}\" e clique no cliente de novo.");
            };
            ClientChips.Children.Add(chip);
        }
        ClientChips.Visibility = names.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
    }

    private void SelectAll_Click(object sender, RoutedEventArgs e)
    {
        if (_view == null) return;
        var visible = _view.Cast<ImportItem>().ToList();
        bool select = !visible.All(i => i.Selected);
        foreach (var i in visible) i.Selected = select;
        UpdateCounts();
    }

    private void ClientBox_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter) { AssignClient(); e.Handled = true; }
    }

    private void AssignClient_Click(object sender, RoutedEventArgs e) => AssignClient();

    private void CreateClient_Click(object sender, RoutedEventArgs e) => CreateClient();

    /// <summary>Cria o cliente (chip) sem precisar ter máquinas marcadas.</summary>
    private void CreateClient()
    {
        var name = ClientBox.Text.Trim();
        if (name.Length == 0) { ClientBox.Focus(); ShowHint("Escreva o nome do cliente."); return; }
        if (!_clients.Any(c => c.Equals(name, StringComparison.CurrentCultureIgnoreCase))) _clients.Add(name);
        ClientBox.Text = "";
        BuildClientChips();
        ShowHint($"\"{name}\" criado. Marque as máquinas e clique no cliente.");
    }

    private void ShowHint(string text)
    {
        HintText.Text = text;
        HintText.Visibility = Visibility.Visible;
    }

    private void AssignClient()
    {
        var name = ClientBox.Text.Trim();
        if (name.Length == 0) { ClientBox.Focus(); return; }
        var marked = _items.Where(i => i.Selected && Eligible(i)).ToList();
        if (marked.Count == 0) { CreateClient(); return; }
        name = _clients.Concat(_items.Select(i => i.Client).OfType<string>())
                       .FirstOrDefault(c => c.Equals(name, StringComparison.CurrentCultureIgnoreCase)) ?? name;
        foreach (var i in marked) { i.Client = name; i.Selected = false; }
        ClientBox.Text = "";
        BuildClientChips();
        UpdateCounts();
    }

    private void ClearClient_Click(object sender, RoutedEventArgs e)
    {
        foreach (var i in _items.Where(i => i.Selected)) { i.Client = null; i.Selected = false; }
        BuildClientChips();
        UpdateCounts();
    }

    private void Unassigned_Changed(object sender, RoutedEventArgs e)
    {
        if (IsLoaded) UpdateCounts();
    }

    // ───────────── Importar ─────────────

    private void Import(IReadOnlyList<(LocalScan.Found, string, string?)> chosen)
    {
        if (chosen.Count == 0) return;

        if (_standalone && !Storage.IsCustomFolder && ImportSession.OtherEloProcesses().Count > 0)
        {
            var answer = MessageBox.Show(this,
                "O Elo está aberto. Para não perder nada, ele precisa ser fechado antes de importar.\n\nFechar o Elo agora?",
                "Importador", MessageBoxButton.OKCancel, MessageBoxImage.Information);
            if (answer != MessageBoxResult.OK) return;
            if (!ImportSession.CloseOtherElo())
            {
                MessageBox.Show(this, "Não consegui fechar o Elo. Feche-o e clique em Importar de novo.",
                    "Importador", MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }
        }

        ImportSession.Summary summary;
        try { summary = _target.Apply(chosen); }
        catch (Exception ex)
        {
            MessageBox.Show(this, "Não foi possível gravar no Elo: " + ex.Message, "Importador",
                MessageBoxButton.OK, MessageBoxImage.Error);
            return;
        }

        Imported?.Invoke();
        DoneTitle.Text = summary.Added > 0 ? $"{Plural(summary.Added, "máquina importada", "máquinas importadas")}!" : "Tudo atualizado!";
        DoneText.Text = (summary.Updated > 0 ? $"{Plural(summary.Updated, "já existia e foi atualizada", "já existiam e foram atualizadas")}. " : "") +
                        (summary.PerGroup.ContainsKey(GeneralTab)
                            ? $"No Elo, abra a aba \"{GeneralTab}\" para renomear e mover cada máquina para a aba do cliente (botão ✎)."
                            : "Cada cliente virou uma aba no Elo: clique no título \"Histórico de conexões\" para trocar de aba.");

        DoneSummary.Children.Clear();
        foreach (var (group, n) in summary.PerGroup.OrderBy(p => p.Key == GeneralTab).ThenBy(p => p.Key))
        {
            var row = new Grid { Margin = new Thickness(0, 0, 0, 8), MaxWidth = 460, HorizontalAlignment = HorizontalAlignment.Left };
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(320) });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            row.Children.Add(new TextBlock { Text = group.Length > 0 ? group : "Histórico (sem aba)", FontSize = 14, FontWeight = FontWeights.SemiBold, TextTrimming = TextTrimming.CharacterEllipsis });
            var count = new TextBlock { Text = Plural(n, "máquina", "máquinas"), FontSize = 13.5, Foreground = (Brush)FindResource("TextDimBrush") };
            Grid.SetColumn(count, 1);
            row.Children.Add(count);
            DoneSummary.Children.Add(row);
        }
        ShowPage(Page.Done);
    }

    private static void OpenElo()
    {
        try
        {
            var installed = Path.Combine(Installer.InstallDir, "Elo.exe");
            var self = Environment.ProcessPath!;
            Process.Start(new ProcessStartInfo(File.Exists(installed) ? installed : self)
            {
                UseShellExecute = false,
                ArgumentList = { "--app" },
            });
        }
        catch (Exception) { }
    }

    // ───────────── Janela ─────────────

    private void Minimize_Click(object sender, RoutedEventArgs e) => WindowState = WindowState.Minimized;

    private void Maximize_Click(object sender, RoutedEventArgs e) =>
        WindowState = WindowState == WindowState.Maximized ? WindowState.Normal : WindowState.Maximized;

    private void Close_Click(object sender, RoutedEventArgs e) => Close();

    private static string Plural(int n, string one, string many) => $"{n} {(n == 1 ? one : many)}";
}
