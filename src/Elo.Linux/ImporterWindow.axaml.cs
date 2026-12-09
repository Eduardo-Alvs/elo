using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Diagnostics;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;
using AcessoRemoto.Controls;
using AcessoRemoto.Models;
using AcessoRemoto.Services;
using Path = Avalonia.Controls.Shapes.Path;

namespace AcessoRemoto;

/// <summary>
/// Importador (Linux): lê as conexões já feitas no AnyDesk e no RustDesk e as traz para o Elo,
/// tudo numa aba ("Organizar") ou separadas por cliente. Abre com "elo --importar" ou pelo menu do Elo.
/// </summary>
public partial class ImporterWindow : Window
{
    private enum Page { Scan, Mode, Clients, Done }

    private readonly IImportTarget _target;
    private readonly bool _standalone;
    private readonly List<string> _clients = new();
    private readonly ObservableCollection<ImportItem> _visible = new();
    private List<ImportItem> _items = new();
    private RemoteApp? _appFilter;
    private Page _page = Page.Scan;
    private bool _byClient;
    private bool _scanned;

    public ImporterWindow() : this(new StorageImportTarget(), true) { }

    public ImporterWindow(IImportTarget target, bool standalone)
    {
        InitializeComponent();
        _target = target;
        _standalone = standalone;
        _clients.AddRange(target.Groups);
        ItemsList.ItemsSource = _visible;
        ShowPage(Page.Scan);
        Opened += async (_, _) => await ScanAsync();
    }

    private IBrush Res(string key) => (IBrush)this.FindResource(key)!;

    // ───────────── 1. Procurar ─────────────

    /// <summary>Procura e preenche a lista (também usado pelas capturas de tela, sem janela).</summary>
    public Task ScanAsync() => _scanTask ??= DoScanAsync();

    private Task? _scanTask;

    private async Task DoScanAsync()
    {
        _scanned = true;
        try
        {
            _items = await Task.Run(() => ImportSession.Scan(_target, out _));
        }
        catch (Exception ex)
        {
            ScanIntro.Text = "Não foi possível ler os dados dos aplicativos: " + ex.Message;
            ScanProgress.IsVisible = false;
            return;
        }

        ScanProgress.IsVisible = false;
        BuildSources();

        int inElo = _items.Count(i => i.InElo);
        if (_items.Count == 0)
        {
            ScanIntro.Text = "Não encontrei conexões feitas pelo AnyDesk ou pelo RustDesk neste computador, com este usuário.";
            NextText.Text = "Fechar";
            NextButton.IsEnabled = true;
            return;
        }

        ScanIntro.Text = $"Encontrei {Plural(_items.Count, "máquina", "máquinas")} em que você já se conectou por este computador." +
                         (inElo > 0 ? $" {Plural(inElo, "já está", "já estão")} no Elo." : "");
        if (inElo > 0)
        {
            IncludeExistingText.Text = inElo == 1
                ? "Incluir a que já está no Elo (completa nome, aba e data)"
                : $"Incluir as {inElo} que já estão no Elo (completa nome, aba e data)";
            IncludeExistingRow.IsVisible = true;
        }

        foreach (var i in _items) i.PropertyChanged += Item_PropertyChanged;
        RefreshList();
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
                : $"{Plural(mine.Count, "máquina", "máquinas")}  ·  {mine.Count(i => i.Name.Length > 0)} com nome" +
                  (mine.Any(i => i.Found.LastSeen != null) ? $"  ·  última em {mine.Max(i => i.Found.LastSeen):dd/MM/yyyy}" : "");

            var grid = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,*") };
            grid.Children.Add(new AppLogo { App = app, Width = 40, Height = 40, CornerRadius = new CornerRadius(10) });
            var text = new StackPanel { Margin = new Thickness(14, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center };
            text.Children.Add(new TextBlock { Text = app.ToString(), FontSize = 15, FontWeight = FontWeight.SemiBold });
            text.Children.Add(new TextBlock
            {
                Text = detail, FontSize = 12.5, Margin = new Thickness(0, 2, 0, 0),
                Foreground = Res(mine.Count > 0 ? "TextDimBrush" : "TextFaintBrush"),
            });
            Grid.SetColumn(text, 1);
            grid.Children.Add(text);

            SourcesPanel.Children.Add(new Border
            {
                CornerRadius = new CornerRadius(12), Padding = new Thickness(16, 14), Margin = new Thickness(0, 0, 0, 10),
                Background = Res("SurfaceBrush"), BorderBrush = Res("LineBrush"), BorderThickness = new Thickness(1),
                Child = grid, Opacity = mine.Count > 0 ? 1 : 0.6,
            });
        }

        var any = _items.Where(i => i.App == RemoteApp.AnyDesk).ToList();
        if (any.Count > 0 && any.All(i => i.Name.Length == 0))
        {
            SourcesPanel.Children.Add(new TextBlock
            {
                Text = "O AnyDesk guarda só os IDs, sem o nome das máquinas. Dá para dar nomes no modo \"Por cliente\" ou depois, no Elo.",
                FontSize = 12, TextWrapping = TextWrapping.Wrap, LineHeight = 17, Margin = new Thickness(2, 2, 0, 0),
                Foreground = Res("TextFaintBrush"),
            });
        }
    }

    private bool Eligible(ImportItem i) => !i.InElo || IncludeExistingBox.IsChecked == true;

    private IEnumerable<ImportItem> EligibleItems => _items.Where(Eligible);

    private void RefreshList()
    {
        var query = SearchBox.Text ?? "";
        _visible.Clear();
        foreach (var i in _items.Where(i => Eligible(i) && (_appFilter == null || i.App == _appFilter) && i.Matches(query)))
            _visible.Add(i);
    }

    private void IncludeExisting_Changed(object? sender, RoutedEventArgs e)
    {
        if (!_scanned) return;
        RefreshList();
        BuildFilters();
        UpdateCounts();
    }

    // ───────────── Navegação ─────────────

    private void ShowPage(Page page)
    {
        _page = page;
        PageScan.IsVisible = page == Page.Scan;
        PageMode.IsVisible = page == Page.Mode;
        PageClients.IsVisible = page == Page.Clients;
        PageDone.IsVisible = page == Page.Done;
        BackButton.IsVisible = page is Page.Mode or Page.Clients;
        UnassignedRow.IsVisible = page == Page.Clients;
        UpdateCounts();
        BuildSteps();
    }

    private string GeneralTab => string.IsNullOrWhiteSpace(GeneralTabBox.Text) ? ImportSession.DefaultGroup : GeneralTabBox.Text.Trim();

    private void UpdateCounts()
    {
        if (ModeIntro == null) return;
        int eligible = EligibleItems.Count();
        ModeIntro.Text = $"{Plural(eligible, "máquina será importada", "máquinas serão importadas")}. Escolha se quer organizar agora ou depois.";

        int selected = _items.Count(i => i.Selected && Eligible(i));
        SelectedText.Text = Plural(selected, "marcada", "marcadas");
        HintText.IsVisible = false;
        SelectAllBox.IsChecked = _visible.Count > 0 && _visible.All(i => i.Selected) ? true
                               : _visible.Any(i => i.Selected) ? null : false;
        EmptyText.IsVisible = _page == Page.Clients && _visible.Count == 0;

        int unassigned = EligibleItems.Count(i => !i.HasClient);
        UnassignedText.Text = $"Levar as {unassigned} sem cliente para \"{GeneralTab}\"";

        NextText.Text = _page switch
        {
            Page.Scan => _scanned && _items.Count == 0 ? "Fechar" : "Continuar",
            Page.Mode => _byClient ? "Continuar" : $"Importar {eligible}",
            Page.Clients => $"Importar {ToImport().Count}",
            _ => _standalone ? "Abrir o Elo" : "Concluir",
        };
        if (_page == Page.Mode) NextButton.IsEnabled = eligible > 0;
        else if (_page == Page.Clients) NextButton.IsEnabled = ToImport().Count > 0;
        else if (_page == Page.Done) NextButton.IsEnabled = true;
    }

    private void BuildSteps()
    {
        var steps = new List<(string Name, Page Page)> { ("Procurar", Page.Scan), ("Como importar", Page.Mode) };
        if (_byClient) steps.Add(("Por cliente", Page.Clients));
        steps.Add(("Concluído", Page.Done));

        int current = steps.FindIndex(s => s.Page == _page);
        StepsPanel.Children.Clear();
        for (int i = 0; i < steps.Count; i++)
        {
            bool done = i < current, now = i == current;
            Control mark = done
                ? new Path { Data = (Geometry)this.FindResource("IconCheck")!, Width = 11, Height = 11, Stretch = Stretch.Uniform, Fill = Res("SuccessBrush") }
                : new TextBlock { Text = (i + 1).ToString(), FontSize = 11.5, FontWeight = FontWeight.SemiBold,
                                  Foreground = now ? Brushes.White : Res("TextDimBrush") };
            mark.HorizontalAlignment = HorizontalAlignment.Center;
            mark.VerticalAlignment = VerticalAlignment.Center;
            var dot = new Border
            {
                Width = 22, Height = 22, CornerRadius = new CornerRadius(11), Child = mark,
                Background = now ? Res("AccentBrush") : done ? new SolidColorBrush(Color.FromArgb(0x33, 0x34, 0xD3, 0x99)) : Res("Surface3Brush"),
            };
            var row = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 0, 14) };
            row.Children.Add(dot);
            row.Children.Add(new TextBlock
            {
                Text = steps[i].Name, Margin = new Thickness(12, 0, 0, 0), FontSize = 13.5, VerticalAlignment = VerticalAlignment.Center,
                FontWeight = now ? FontWeight.SemiBold : FontWeight.Normal,
                Foreground = Res(now ? "TextBrush" : done ? "TextDimBrush" : "TextFaintBrush"),
            });
            StepsPanel.Children.Add(row);
        }
    }

    private async void Next_Click(object? sender, RoutedEventArgs e)
    {
        switch (_page)
        {
            case Page.Scan:
                if (_items.Count == 0) { Close(); return; }
                ShowPage(Page.Mode);
                break;
            case Page.Mode:
                if (_byClient) ShowPage(Page.Clients);
                else await Import(EligibleItems.Select(i => (i.Found, i.Name, (string?)GeneralTab)).ToList());
                break;
            case Page.Clients:
                await Import(ToImport());
                break;
            case Page.Done:
                if (_standalone) OpenElo();
                Close();
                break;
        }
    }

    private void Back_Click(object? sender, RoutedEventArgs e) => ShowPage(_page == Page.Clients ? Page.Mode : Page.Scan);

    private void SetMode(bool byClient)
    {
        _byClient = byClient;
        ModeGeneral.Classes.Set("chosen", !byClient);
        ModeClients.Classes.Set("chosen", byClient);
        UpdateCounts();
        BuildSteps();
    }

    private void ModeGeneral_Click(object? sender, RoutedEventArgs e) => SetMode(false);
    private void ModeClients_Click(object? sender, RoutedEventArgs e) => SetMode(true);
    private void GeneralTabBox_GotFocus(object? sender, GotFocusEventArgs e) => SetMode(false);
    private void GeneralTab_Changed(object? sender, TextChangedEventArgs e) => UpdateCounts();

    /// <summary>Só para as capturas de tela: vai direto a uma etapa.</summary>
    public void GoToForCapture(string page)
    {
        if (page is "modo" or "clientes") ShowPage(Page.Mode);
        if (page == "clientes") { SetMode(true); ShowPage(Page.Clients); }
    }

    /// <summary>Só para as capturas de tela: define o cliente das máquinas cujo nome contém o texto.</summary>
    public void AssignForCapture(string nameContains, string client)
    {
        foreach (var i in _items.Where(i => i.Name.Contains(nameContains, StringComparison.CurrentCultureIgnoreCase) ||
                                            i.Id.Contains(nameContains))) i.Client = client;
        BuildClientChips();
        UpdateCounts();
    }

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

    private void Search_Changed(object? sender, TextChangedEventArgs e)
    {
        if (!_scanned) return;
        RefreshList();
        UpdateCounts();
    }

    private void BuildFilters()
    {
        FilterPanel.Children.Clear();
        foreach (var app in new RemoteApp?[] { null, RemoteApp.AnyDesk, RemoteApp.RustDesk })
        {
            int count = EligibleItems.Count(i => app == null || i.App == app);
            if (app != null && count == 0) continue;
            var chip = new Button { Classes = { "f", "chip" }, Content = $"{app?.ToString() ?? "Todos"}  {count}", Padding = new Thickness(12, 6) };
            if (_appFilter == app) chip.Classes.Add("active");
            chip.Click += (_, _) => { _appFilter = app; BuildFilters(); RefreshList(); UpdateCounts(); };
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
            var chip = new Button { Classes = { "f", "chip" }, Content = n > 0 ? $"{name}  ·  {n}" : name };
            ToolTip.SetTip(chip, "Usar este cliente");
            chip.Click += (_, _) =>
            {
                if (_items.Any(i => i.Selected && Eligible(i))) { ClientBox.Text = name; AssignClient(); }
                else ShowHint($"Marque as máquinas de \"{name}\" e clique no cliente de novo.");
            };
            ClientChips.Children.Add(chip);
        }
        ClientChips.IsVisible = names.Count > 0;
    }

    private void SelectAll_Click(object? sender, RoutedEventArgs e)
    {
        bool select = !_visible.All(i => i.Selected);
        foreach (var i in _visible) i.Selected = select;
        UpdateCounts();
    }

    private void ClientBox_KeyDown(object? sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter) { AssignClient(); e.Handled = true; }
    }

    private void AssignClient_Click(object? sender, RoutedEventArgs e) => AssignClient();

    private void CreateClient_Click(object? sender, RoutedEventArgs e) => CreateClient();

    /// <summary>Cria o cliente (chip) sem precisar ter máquinas marcadas.</summary>
    private void CreateClient()
    {
        var name = (ClientBox.Text ?? "").Trim();
        if (name.Length == 0) { ClientBox.Focus(); ShowHint("Escreva o nome do cliente."); return; }
        if (!_clients.Any(c => c.Equals(name, StringComparison.CurrentCultureIgnoreCase))) _clients.Add(name);
        ClientBox.Text = "";
        BuildClientChips();
        ShowHint($"\"{name}\" criado. Marque as máquinas e clique no cliente.");
    }

    private void ShowHint(string text)
    {
        HintText.Text = text;
        HintText.IsVisible = true;
    }

    private void AssignClient()
    {
        var name = (ClientBox.Text ?? "").Trim();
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

    private void ClearClient_Click(object? sender, RoutedEventArgs e)
    {
        foreach (var i in _items.Where(i => i.Selected)) { i.Client = null; i.Selected = false; }
        BuildClientChips();
        UpdateCounts();
    }

    private void Unassigned_Changed(object? sender, RoutedEventArgs e)
    {
        if (_scanned) UpdateCounts();
    }

    // ───────────── Importar ─────────────

    private async Task Import(IReadOnlyList<(LocalScan.Found, string, string?)> chosen)
    {
        if (chosen.Count == 0) return;

        if (_standalone && !Storage.IsCustomFolder && ImportSession.OtherEloProcesses().Count > 0)
        {
            if (!await MessageWindow.Confirm(this, "O Elo está aberto",
                    "Para não perder nada, o Elo precisa ser fechado antes de importar. Fechar o Elo agora?", "Fechar e importar"))
                return;
            if (!ImportSession.CloseOtherElo())
            {
                await MessageWindow.Show(this, "Importador", "Não consegui fechar o Elo. Feche-o e clique em Importar de novo.");
                return;
            }
        }

        ImportSession.Summary summary;
        try { summary = _target.Apply(chosen); }
        catch (Exception ex)
        {
            await MessageWindow.Show(this, "Importador", "Não foi possível gravar no Elo: " + ex.Message);
            return;
        }
        ShowSummary(summary);
    }

    private void ShowSummary(ImportSession.Summary summary)
    {
        DoneTitle.Text = summary.Added > 0 ? $"{Plural(summary.Added, "máquina importada", "máquinas importadas")}!" : "Tudo atualizado!";
        DoneText.Text = (summary.Updated > 0 ? $"{Plural(summary.Updated, "já existia e foi atualizada", "já existiam e foram atualizadas")}. " : "") +
                        (summary.PerGroup.ContainsKey(GeneralTab)
                            ? $"No Elo, abra a aba \"{GeneralTab}\" para renomear e mover cada máquina para a aba do cliente (botão de editar)."
                            : "Cada cliente virou uma aba no Elo: clique no título \"Histórico de conexões\" para trocar de aba.");

        DoneSummary.Children.Clear();
        foreach (var (group, n) in summary.PerGroup.OrderBy(p => p.Key == GeneralTab).ThenBy(p => p.Key))
        {
            var row = new Grid { ColumnDefinitions = new ColumnDefinitions("320,Auto"), Margin = new Thickness(0, 0, 0, 8) };
            row.Children.Add(new TextBlock { Text = group.Length > 0 ? group : "Histórico (sem aba)", FontSize = 14, FontWeight = FontWeight.SemiBold,
                                             TextTrimming = TextTrimming.CharacterEllipsis });
            var count = new TextBlock { Text = Plural(n, "máquina", "máquinas"), FontSize = 13.5, Foreground = Res("TextDimBrush") };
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
            var self = Environment.ProcessPath;
            // Dentro do AppImage, o executável é temporário: abre pelo próprio AppImage.
            var appImage = Environment.GetEnvironmentVariable("APPIMAGE");
            var exe = !string.IsNullOrEmpty(appImage) ? appImage : self;
            if (exe != null) Process.Start(new ProcessStartInfo(exe) { UseShellExecute = false, ArgumentList = { "--app" } });
        }
        catch (Exception) { }
    }

    private static string Plural(int n, string one, string many) => $"{n} {(n == 1 ? one : many)}";
}
