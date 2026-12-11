using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using AcessoRemoto.Models;
using AcessoRemoto.Services;
using Microsoft.Win32;

namespace AcessoRemoto;

public partial class MainWindow : Window
{
    private readonly ObservableCollection<HistoryEntry> _history;
    private readonly ICollectionView _view;
    private readonly AppSettings _settings;
    private readonly DispatcherTimer _toastTimer = new() { Interval = TimeSpan.FromSeconds(4.5) };
    private readonly DispatcherTimer _clockTimer = new() { Interval = TimeSpan.FromSeconds(30) };

    private RemoteApp _recommended = RemoteApp.AnyDesk;
    private Attempt? _lastAttempt;
    private readonly HashSet<RemoteApp> _tried = new();
    private (HistoryEntry Entry, int Index)? _lastRemoved;
    private Action? _toastAction;
    private string? _dismissedClip;
    private string? _autoName;
    /// <summary>ID a que o nome e a senha do formulário pertencem; trocar o ID apaga os dois.</summary>
    private string? _formId;
    private bool _fillingForm;

    // Abas: null = "Últimos acessos" (todos)
    private string? _activeGroup;

    /// <summary>Aba "Todas as abas": lista dos clientes em vez das máquinas.</summary>
    private bool _overview;

    /// <summary>Voltar / avançar entre as abas visitadas.</summary>
    private readonly TabNavigation _nav = new();
    private HistoryEntry? _editing;
    private string? _editGroup;
    private string? _editBranch;
    /// <summary>Filial aberta dentro da aba (null = todas).</summary>
    private string? _activeBranch;
    private bool _tabRename;

    private sealed record Attempt(string Id, string Name, string? Password, RemoteApp App);

    public MainWindow()
    {
        InitializeComponent();

        // --no-activate: abre sem tomar o foco do teclado (útil ao iniciar junto com o Windows).
        if (Environment.GetCommandLineArgs().Contains("--no-activate", StringComparer.OrdinalIgnoreCase))
            ShowActivated = false;

        _settings = Storage.LoadSettings();
        _history = new ObservableCollection<HistoryEntry>(
            Storage.LoadHistory().OrderByDescending(h => h.LastAccess));
        _view = System.Windows.Data.CollectionViewSource.GetDefaultView(_history);
        _view.Filter = FilterHistory;
        HistoryList.ItemsSource = _view;
        _history.CollectionChanged += (_, _) => UpdateHistoryHeader();

        // Garante que toda aba usada no histórico exista na lista de abas.
        foreach (var g in _history.Select(h => h.Group).OfType<string>().Distinct(StringComparer.OrdinalIgnoreCase))
            if (!_settings.Groups.Contains(g, StringComparer.OrdinalIgnoreCase)) _settings.Groups.Add(g);

        _overview = _settings.Groups.Count > 0;

        DetectApps();
        ApplyViewMode();
        ApplySort();
        UpdateHistoryHeader();
        UpdateRecommendation();

        _toastTimer.Tick += (_, _) => HideToast();
        _clockTimer.Tick += (_, _) => { foreach (var h in _history) h.RefreshTime(); };
        _clockTimer.Start();

        Loaded += (_, _) => { IdBox.Focus(); CheckClipboard(); };
        Activated += (_, _) => CheckClipboard();
        StateChanged += (_, _) => OnStateChanged();
        PreviewKeyDown += Window_PreviewKeyDown;
        PreviewMouseUp += Window_PreviewMouseUp;
        AllowDrop = true;
        DragOver += Window_DragOver;
        Drop += Window_Drop;
    }

    // ───────────────────────── Conexão ─────────────────────────

    private void AppButton_Click(object sender, RoutedEventArgs e)
    {
        if (AppOf(sender) is { } app) ConnectFromForm(app);
    }

    private static RemoteApp? AppOf(object sender)
    {
        var raw = (sender as Button)?.CommandParameter ?? (sender as FrameworkElement)?.Tag;
        return raw is string s && Enum.TryParse<RemoteApp>(s, out var app) ? app : null;
    }

    private void ConnectFromForm(RemoteApp app)
    {
        var id = IdFormat.Normalize(IdBox.Text);
        if (!IdFormat.IsValid(id))
        {
            ShowToast(id.Length == 0 ? "Informe o ID ou o endereço do cliente." : "ID inválido. Use apenas letras, números, @ . _ : -",
                error: true);
            IdBox.Focus();
            IdBox.SelectAll();
            return;
        }

        var password = string.IsNullOrEmpty(PasswordBox.Password) ? null : PasswordBox.Password;
        Connect(new Attempt(id, NameBox.Text.Trim(), password, app));
    }

    private void Connect(Attempt attempt)
    {
        var exe = EnsureExecutable(attempt.App);
        if (exe == null) return;

        // Sem senha digitada: usa a salva para este ID, se houver.
        bool savedPassword = false;
        if (attempt.Password == null && Find(attempt.Id) is { } known &&
            string.Equals(known.IdFor(attempt.App), attempt.Id, StringComparison.OrdinalIgnoreCase) &&
            known.PasswordFor(attempt.App) is { } stored)
        {
            attempt = attempt with { Password = stored };
            savedPassword = true;
        }

        if (!attempt.App.Accepts(attempt.Id))
        {
            ShowToast(attempt.App == RemoteApp.RDP
                ? "RDP precisa de um IP ou nome de rede (ex.: 192.168.0.10). Tentando mesmo assim."
                : $"Isso parece um endereço de rede; o {attempt.App} usa ID. Tentando mesmo assim.", error: true);
        }

        try
        {
            RemoteLauncher.Launch(attempt.App, exe, attempt.Id, attempt.Password);
        }
        catch (Exception ex)
        {
            ShowToast($"Não foi possível abrir o {attempt.App}: {ex.Message}", error: true);
            return;
        }

        var entry = Find(attempt.Id);
        if (entry == null)
        {
            entry = new HistoryEntry { RemoteId = attempt.Id, App = attempt.App };
            // Conectou com uma aba aberta: a máquina nova entra nela.
            if (_activeGroup != null && SearchBox.Text.Trim().Length == 0)
            {
                entry.Group = _activeGroup;
                entry.Branch = _activeBranch;
            }
            _history.Insert(0, entry);
        }
        else
        {
            var index = _history.IndexOf(entry);
            if (index > 0) _history.Move(index, 0);
        }

        var before = entry.App;
        entry.Use(attempt.App, attempt.Id);
        if (!entry.IsMulti && before != attempt.App) entry.Confirmed = false;
        if (!string.IsNullOrWhiteSpace(attempt.Name)) entry.Name = attempt.Name;
        entry.LastAccess = DateTime.Now;
        entry.Count++;
        SaveHistory();

        if (_lastAttempt == null || !_lastAttempt.Id.Equals(attempt.Id, StringComparison.OrdinalIgnoreCase))
            _tried.Clear();
        _tried.Add(attempt.App);
        _lastAttempt = attempt;
        if (_settings.SortMode != "recentes") _view.Refresh();
        ShowAttemptBanner(attempt, entry);
        if (attempt.App == RemoteApp.RDP && attempt.Password != null)
            ShowToast("No RDP, usuário e senha são digitados na janela do Windows.");
        else if (savedPassword)
            ShowToast($"Usando a senha salva do {attempt.App}.", icon: "\uE72E");
        UpdateRecommendation();
        HistoryList.ScrollIntoView(entry);
    }

    private string? EnsureExecutable(RemoteApp app)
    {
        var path = _settings.GetPath(app);
        if (!string.IsNullOrEmpty(path) && File.Exists(path)) return path;

        path = RemoteLauncher.Detect(app);
        if (path == null)
        {
            ShowToast($"{app} não encontrado neste computador. Localize o executável.", error: true);
            path = BrowseExecutable(app);
        }

        if (path == null) return null;
        SetPath(app, path);
        return path;
    }

    private void ShowAttemptBanner(Attempt attempt, HistoryEntry entry)
    {
        AttemptDot.Fill = BrushFor(attempt.App);
        AttemptText.Text = $"Abrindo {attempt.App} → {IdFormat.Pretty(attempt.Id)}" +
                           (string.IsNullOrWhiteSpace(entry.Name) ? "" : $"  ({entry.Name})");

        var next = NextCandidate(attempt.Id);
        TryOtherButton.Tag = next?.ToString();
        TryOtherButton.Visibility = next != null ? Visibility.Visible : Visibility.Collapsed;
        Grid.SetColumnSpan(WorkedButton, next != null ? 1 : 3);
        TryOtherText.Text = $"Não, tentar {next}";
        AttemptSub.Text = attempt.App == RemoteApp.RDP
            ? "Entre com usuário e senha na janela do Windows. Conectou?"
            : "A janela da sessão abre no próprio aplicativo. Conectou?";

        AttemptBanner.Visibility = Visibility.Visible;
        ShortcutsText.Visibility = Visibility.Collapsed;
        IntroText.Visibility = Visibility.Collapsed;
        AttemptBanner.BeginAnimation(OpacityProperty, new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(220)));
    }

    private void HideAttemptBanner()
    {
        AttemptBanner.Visibility = Visibility.Collapsed;
        ShortcutsText.Visibility = Visibility.Visible;
        IntroText.Visibility = Visibility.Visible;
    }

    /// <summary>Próximo app compatível e instalado que ainda não foi tentado para este ID.</summary>
    private RemoteApp? NextCandidate(string id)
    {
        var order = IdFormat.IsAddress(id) ? new[] { RemoteApp.RDP } : RemoteApps.ById;
        foreach (var app in order)
            if (!_tried.Contains(app) && IsAvailable(app)) return app;
        return null;
    }

    private bool IsAvailable(RemoteApp app)
    {
        var path = _settings.GetPath(app);
        return !string.IsNullOrEmpty(path) && File.Exists(path);
    }

    private void Worked_Click(object sender, RoutedEventArgs e)
    {
        if (_lastAttempt == null) return;
        var entry = Find(_lastAttempt.Id);
        if (entry != null)
        {
            entry.Use(_lastAttempt.App, _lastAttempt.Id);
            entry.Confirmed = true;
            // Conectou com uma senha digitada: guarda para a próxima vez.
            if (_lastAttempt.Password is { Length: > 0 } pw && _lastAttempt.App != RemoteApp.RDP &&
                entry.PasswordFor(_lastAttempt.App) != pw)
                entry.SetPassword(_lastAttempt.App, pw);
            SaveHistory();
        }
        HideAttemptBanner();
        ShowToast($"Anotado: {IdFormat.Pretty(_lastAttempt.Id)} usa {_lastAttempt.App}.", icon: "\uE73E");
        UpdateRecommendation();
    }

    private void TryOther_Click(object sender, RoutedEventArgs e)
    {
        if (_lastAttempt == null || AppOf(TryOtherButton) is not { } next) return;
        // Perfil com ID próprio para o próximo app: usa esse ID.
        var id = Find(_lastAttempt.Id)?.IdFor(next) ?? _lastAttempt.Id;
        Connect(_lastAttempt with { App = next, Id = id });
    }

    // ───────────────────────── Formulário ─────────────────────────

    private void IdBox_TextChanged(object sender, TextChangedEventArgs e)
    {
        // Digitou outro ID: o nome e a senha eram do acesso anterior.
        var id = IdFormat.Normalize(IdBox.Text);
        if (!_fillingForm && _formId != null && !id.Equals(_formId, StringComparison.OrdinalIgnoreCase))
        {
            _formId = null;
            NameBox.Text = "";
            _autoName = null;
            PasswordBox.Password = "";
        }
        UpdateRecommendation();
        if (IdBox.Text.Length > 0) ClipChip.Visibility = Visibility.Collapsed;
    }

    private void UpdateRecommendation()
    {
        var id = IdFormat.Normalize(IdBox.Text);
        var entry = id.Length > 0 ? Find(id) : null;

        if (entry != null)
        {
            var app = entry.AppOf(id) ?? entry.App;
            _recommended = app;
            HintDot.Fill = BrushFor(app);
            HintText.Text = entry.IsMulti
                ? $"{entry.DisplayName}: este é o ID do {app} (o perfil também tem {string.Join(" e ", entry.Ids.Keys.Where(a => a != app))})."
                : entry.Confirmed
                ? $"{entry.DisplayName}: funciona no {entry.App} (confirmado)."
                : $"{entry.DisplayName}: último acesso tentado pelo {entry.App}.";
            if (string.IsNullOrWhiteSpace(NameBox.Text) || NameBox.Text == _autoName)
            {
                NameBox.Text = entry.Name;
                _autoName = entry.Name;
            }
        }
        else if (IdFormat.IsAddress(id))
        {
            _recommended = RemoteApp.RDP;
            HintDot.Fill = BrushFor(RemoteApp.RDP);
            HintText.Text = "Endereço de rede detectado: use a Área de Trabalho Remota (RDP).";
        }
        else if (id.Contains("@ad", StringComparison.OrdinalIgnoreCase))
        {
            _recommended = RemoteApp.AnyDesk;
            HintDot.Fill = BrushFor(RemoteApp.AnyDesk);
            HintText.Text = "Alias do AnyDesk detectado (@ad).";
        }
        else if (id.Length > 0)
        {
            _recommended = MostUsedApp();
            HintDot.Fill = (Brush)FindResource("AccentBrush");
            HintText.Text = $"ID novo. Tente o {_recommended}; se não conectar, tente o próximo.";
        }
        else
        {
            _recommended = MostUsedApp();
            HintDot.Fill = (Brush)FindResource("TextFaintBrush");
            HintText.Text = "Digite ou cole o ID (ou IP, para RDP).";
        }

        if (entry == null && _autoName != null && NameBox.Text == _autoName)
        {
            NameBox.Text = "";
            _autoName = null;
        }

        bool show = id.Length > 0;
        foreach (var (app, badge) in new[] { (RemoteApp.AnyDesk, AnyRec), (RemoteApp.RustDesk, RustRec),
                                             (RemoteApp.TeamViewer, TvRec), (RemoteApp.RDP, RdpRec) })
            badge.Visibility = show && _recommended == app ? Visibility.Visible : Visibility.Collapsed;
    }

    /// <summary>App por ID mais usado (priorizando os confirmados) e instalado; AnyDesk por padrão.</summary>
    private RemoteApp MostUsedApp()
    {
        var pool = _history.Where(h => h.Confirmed && h.App != RemoteApp.RDP).ToList();
        if (pool.Count == 0) pool = _history.Where(h => h.App != RemoteApp.RDP).ToList();
        var ranked = RemoteApps.ById
            .Where(IsAvailable)
            .OrderByDescending(a => pool.Count(h => h.App == a))
            .ToList();
        return ranked.Count > 0 ? ranked[0] : RemoteApp.AnyDesk;
    }

    private void Field_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter)
        {
            e.Handled = true;
            ConnectFromForm(_recommended);
        }
    }

    private void Window_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.System && Keyboard.Modifiers == ModifierKeys.Alt && e.SystemKey is Key.Left or Key.Right)
        {
            e.Handled = true;
            GoTo(e.SystemKey == Key.Left ? _nav.Back() : _nav.Forward());
        }
        else if (e.Key == Key.F2) { e.Handled = true; ConnectFromForm(RemoteApp.AnyDesk); }
        else if (e.Key == Key.F3) { e.Handled = true; ConnectFromForm(RemoteApp.RustDesk); }
        else if (e.Key == Key.F4) { e.Handled = true; ConnectFromForm(RemoteApp.TeamViewer); }
        else if (e.Key == Key.F5) { e.Handled = true; ConnectFromForm(RemoteApp.RDP); }
        else if (e.Key == Key.Escape && AttemptBanner.Visibility == Visibility.Visible)
        {
            e.Handled = true;
            HideAttemptBanner();
        }
    }

    private void NameBox_LostFocus(object sender, KeyboardFocusChangedEventArgs e)
    {
        var entry = Find(IdFormat.Normalize(IdBox.Text));
        var name = NameBox.Text.Trim();
        if (entry != null && name.Length > 0 && name != entry.Name)
        {
            entry.Name = name;
            SaveHistory();
            UpdateRecommendation();
        }
    }

    private void PasswordBox_PasswordChanged(object sender, RoutedEventArgs e)
    {
        PasswordPlaceholder.Visibility = PasswordBox.Password.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
        MarkFormId();
    }

    private void NameBox_TextChanged(object sender, TextChangedEventArgs e) => MarkFormId();

    /// <summary>Nome ou senha preenchidos: passam a valer para o ID que está no campo.</summary>
    private void MarkFormId()
    {
        if (_fillingForm || IdBox == null) return;
        var id = IdFormat.Normalize(IdBox.Text);
        bool filled = NameBox.Text.Trim().Length > 0 || PasswordBox.Password.Length > 0;
        _formId = filled && id.Length > 0 ? id : null;
    }

    private void Paste_Click(object sender, RoutedEventArgs e)
    {
        var text = TryGetClipboard();
        if (string.IsNullOrWhiteSpace(text))
        {
            ShowToast("A área de transferência está vazia.", error: true);
            return;
        }
        FillForm(IdFormat.Normalize(text), keepName: false);
    }

    private void CheckClipboard()
    {
        if (IdBox.Text.Length > 0) { ClipChip.Visibility = Visibility.Collapsed; return; }
        var text = TryGetClipboard();
        if (!IdFormat.LooksLikeId(text)) { ClipChip.Visibility = Visibility.Collapsed; return; }

        var id = IdFormat.Normalize(text);
        if (id == _dismissedClip) return;
        ClipChipText.Text = $"Usar ID copiado: {IdFormat.Pretty(id)}";
        ClipChip.Tag = id;
        ClipChip.Visibility = Visibility.Visible;
    }

    private void ClipChip_Click(object sender, RoutedEventArgs e)
    {
        if (ClipChip.Tag is string id)
        {
            _dismissedClip = id;
            FillForm(id, keepName: false);
        }
    }

    private static string? TryGetClipboard()
    {
        try { return Clipboard.ContainsText() ? Clipboard.GetText() : null; }
        catch { return null; }
    }

    private void FillForm(string id, bool keepName, string? name = null)
    {
        _fillingForm = true;
        try { FillFormCore(id, keepName, name); }
        finally { _fillingForm = false; }
        MarkFormId();
    }

    private void FillFormCore(string id, bool keepName, string? name)
    {
        if (!keepName)
        {
            NameBox.Text = name ?? "";
            _autoName = string.IsNullOrEmpty(name) ? null : name;
        }
        PasswordBox.Password = "";
        IdBox.Text = IdFormat.Pretty(id);
        IdBox.CaretIndex = IdBox.Text.Length;
        IdBox.Focus();
    }

    // ───────────────────────── Histórico ─────────────────────────

    private HistoryEntry? Find(string id) =>
        _history.FirstOrDefault(h => h.RemoteId.Equals(id, StringComparison.OrdinalIgnoreCase))
        ?? _history.FirstOrDefault(h => h.HasId(id));

    private bool FilterHistory(object o)
    {
        var h = (HistoryEntry)o;
        var q = SearchBox?.Text.Trim() ?? "";

        // Com busca: procura em todas as abas.
        if (q.Length > 0)
        {
            var qId = IdFormat.Normalize(q);
            return h.Name.Contains(q, StringComparison.OrdinalIgnoreCase)
                   || h.AllIds.Any(i => i.Contains(qId, StringComparison.OrdinalIgnoreCase)
                                        || i.Contains(q, StringComparison.OrdinalIgnoreCase))
                   || h.AppName.Contains(q, StringComparison.OrdinalIgnoreCase)
                   || (h.Group?.Contains(q, StringComparison.OrdinalIgnoreCase) ?? false)
                   || (h.Branch?.Contains(q, StringComparison.OrdinalIgnoreCase) ?? false);
        }

        return _activeGroup == null ||
               (string.Equals(h.Group, _activeGroup, StringComparison.OrdinalIgnoreCase) &&
                (_activeBranch == null || string.Equals(h.Branch, _activeBranch, StringComparison.OrdinalIgnoreCase)));
    }

    private void SearchBox_TextChanged(object sender, TextChangedEventArgs e) => RefreshHistoryView();

    private void UpdateHistoryHeader()
    {
        bool searching = SearchBox.Text.Trim().Length > 0;
        _nav.Observe(new TabView(_overview, _overview ? null : _activeGroup, _overview ? null : _activeBranch));
        UpdateNavButtons();
        var visible = _view.Cast<HistoryEntry>().ToList();

        string Summary(IReadOnlyCollection<HistoryEntry> items, string noun, string plural)
        {
            var perApp = RemoteApps.All
                .Select(a => (App: a, N: items.Count(h => h.Ids.ContainsKey(a))))
                .Where(x => x.N > 0)
                .Select(x => $"{x.N} {x.App}");
            return string.Join("  ·  ", perApp.Prepend($"{items.Count} {(items.Count == 1 ? noun : plural)}"));
        }

        if (searching)
        {
            HistoryTitle.Text = "Resultados da busca";
            HistoryCount.Text = visible.Count == 0
                ? "Nada encontrado em nenhuma aba"
                : $"{visible.Count} {(visible.Count == 1 ? "encontrado" : "encontrados")} em todas as abas";
        }
        else if (_overview)
        {
            int inTabs = _history.Count(h => h.Group != null);
            HistoryTitle.Text = "Todas as abas";
            HistoryCount.Text = _settings.Groups.Count == 0
                ? "Nenhum cliente ainda"
                : $"{_settings.Groups.Count} {(_settings.Groups.Count == 1 ? "cliente" : "clientes")}  ·  " +
                  $"{inTabs} {(inTabs == 1 ? "máquina" : "máquinas")} em abas";
        }
        else if (_activeGroup != null)
        {
            HistoryTitle.Text = _activeGroup;
            TitleAvatar.Content = GroupAvatar(_activeGroup, 30);
            HistoryCount.Text = visible.Count == 0
                ? (_activeBranch != null ? "Nenhuma máquina nesta filial" : "Nenhuma máquina nesta aba")
                : Summary(visible, "máquina", "máquinas");
        }
        else
        {
            HistoryTitle.Text = "Histórico de conexões";
            HistoryCount.Text = _history.Count == 0 ? "Nenhum cliente salvo" : Summary(_history, "acesso", "acessos");
        }
        TabMenuButton.Visibility = _activeGroup != null && !searching ? Visibility.Visible : Visibility.Collapsed;
        TitleAvatar.Visibility = _activeGroup != null && !searching && !_overview ? Visibility.Visible : Visibility.Collapsed;
        // "group": aba aberta (a linha mostra só a filial); "branch": filial aberta (nem a filial).
        HistoryList.Tag = _activeGroup == null || searching ? null : _activeBranch != null ? "branch" : "group";

        bool overview = _overview && !searching;
        HistoryList.Visibility = overview ? Visibility.Collapsed : Visibility.Visible;
        ClientsView.Visibility = overview ? Visibility.Visible : Visibility.Collapsed;
        ViewButton.Visibility = SortButton.Visibility = overview ? Visibility.Collapsed : Visibility.Visible;
        if (overview) BuildClients();
        BuildBranchBar(show: _activeGroup != null && !searching && !_overview);

        EmptyState.Visibility = (overview ? _settings.Groups.Count == 0 : visible.Count == 0)
            ? Visibility.Visible : Visibility.Collapsed;
        (EmptyTitle.Text, EmptyText.Text) = overview
            ? ("Nenhum cliente ainda", "Crie uma aba para cada cliente no + ao lado do título, ou use o Importador.")
            : searching
            ? ("Nada encontrado", "Nenhum acesso de nenhuma aba corresponde à busca.")
            : _activeGroup != null
                ? ("Nenhuma máquina aqui ainda",
                   "Conecte com esta aba aberta, ou use o botão ✎ de um acesso para movê-lo para cá.")
                : ("Nenhum acesso ainda", "As conexões feitas aparecem aqui, lembrando qual aplicativo funcionou.");

        RebuildTabs();
    }

    // ───────────────────────── Abas ─────────────────────────

    /// <summary>Monta a lista de abas que abre ao clicar no título.</summary>
    private void RebuildTabs()
    {
        bool searching = SearchBox.Text.Trim().Length > 0;
        TabsPanel.Children.Clear();
        TabsPanel.Children.Add(MakeTab(null, "Todas as abas", _settings.Groups.Count, !searching && _overview, overview: true));
        TabsPanel.Children.Add(MakeTab(null, "Histórico de conexões", _history.Count, !searching && !_overview && _activeGroup == null));
        foreach (var g in _settings.Groups)
        {
            int n = _history.Count(h => string.Equals(h.Group, g, StringComparison.OrdinalIgnoreCase));
            TabsPanel.Children.Add(MakeTab(g, g, n, !searching && !_overview && string.Equals(_activeGroup, g, StringComparison.OrdinalIgnoreCase)));
        }
    }

    // ───────────────────────── Filiais (subabas) ─────────────────────────

    /// <summary>Chips das filiais da aba aberta: Todas · Matriz · Cecília … · + Filial.</summary>
    private void BuildBranchBar(bool show)
    {
        BranchBar.Children.Clear();
        BranchBar.Visibility = show ? Visibility.Visible : Visibility.Collapsed;
        if (!show || _activeGroup is not { } group) return;

        var inGroup = _history.Where(h => string.Equals(h.Group, group, StringComparison.OrdinalIgnoreCase)).ToList();
        var branches = BranchList.Get(_settings, group);
        if (_activeBranch != null && !branches.Contains(_activeBranch, StringComparer.OrdinalIgnoreCase)) _activeBranch = null;

        Button Chip(string text, int? count, bool active, string? help)
        {
            var content = new StackPanel { Orientation = Orientation.Horizontal };
            content.Children.Add(new TextBlock { Text = text });
            if (count != null)
                content.Children.Add(new TextBlock
                {
                    Text = count.Value.ToString(), Margin = new Thickness(7, 0, 0, 0), FontWeight = FontWeights.Normal,
                    Foreground = (Brush)FindResource(active ? "TextBrush" : "TextFaintBrush"),
                });
            var chip = new Button
            {
                Style = (Style)FindResource("TabChip"), Tag = active ? "active" : null,
                Padding = new Thickness(12, 5, 12, 5), FontSize = 12.5, Content = content, ToolTip = help,
            };
            System.Windows.Automation.AutomationProperties.SetName(chip, text);
            BranchBar.Children.Add(chip);
            return chip;
        }

        if (branches.Count > 0)
            Chip("Todas", inGroup.Count, _activeBranch == null, "Todas as máquinas da aba").Click += (_, _) => SetBranch(null);
        foreach (var b in branches)
        {
            bool active = string.Equals(b, _activeBranch, StringComparison.OrdinalIgnoreCase);
            int n = inGroup.Count(h => string.Equals(h.Branch, b, StringComparison.OrdinalIgnoreCase));
            var chip = Chip(b, n, active, active ? "Clique de novo para renomear ou excluir" : $"Só a filial {b}");
            chip.Click += (_, _) =>
            {
                if (string.Equals(_activeBranch, b, StringComparison.OrdinalIgnoreCase)) BranchMenu(chip, group, b);
                else SetBranch(b);
            };
        }
        int loose = inGroup.Count(h => h.Branch == null);
        if (branches.Count > 0 && loose > 0 && _activeBranch == null)
            BranchBar.Children.Add(new TextBlock
            {
                Text = $"{loose} sem filial", FontSize = 12, Margin = new Thickness(4, 6, 10, 0),
                Foreground = (Brush)FindResource("TextFaintBrush"),
            });

        var add = Chip(branches.Count == 0 ? "+ Criar filial" : "+ Filial", null, false,
                       "Divida a aba em filiais, lojas ou unidades");
        add.Foreground = (Brush)FindResource("AccentBrush");
        add.Click += (_, _) => NewBranch(group);
    }

    private void SetBranch(string? branch)
    {
        _activeBranch = branch;
        RefreshHistoryView();
    }

    private void NewBranch(string group)
    {
        var name = TextPrompt.Ask(this, "Nova filial",
            $"Crie uma filial dentro de {group} (ex.: Matriz, Loja 2, Centro). Conectar com ela aberta já salva a máquina nela.",
            "Criar filial", watermark: "Nome da filial");
        if (name == null) return;
        var branch = BranchList.Ensure(_settings, group, name);
        TrySaveSettings();
        SetBranch(branch);
    }

    private void BranchMenu(FrameworkElement target, string group, string branch) => ShowMenu(target, branch, new[]
    {
        new MenuEntry("Renomear filial", () => RenameBranch(group, branch), IconKey: "IconEdit"),
        new MenuEntry("Excluir filial", () => DeleteBranch(group, branch), IconKey: "IconDelete", Danger: true,
                      Hint: "As máquinas continuam na aba"),
    });

    private void RenameBranch(string group, string branch)
    {
        var name = TextPrompt.Ask(this, "Renomear filial", $"Novo nome para a filial {branch} de {group}.", "Salvar", branch);
        if (name == null || name == branch) return;
        if (BranchList.Get(_settings, group).Any(b => b.Equals(name, StringComparison.OrdinalIgnoreCase) &&
                                                     !b.Equals(branch, StringComparison.OrdinalIgnoreCase)))
        {
            ShowToast($"Já existe uma filial chamada \"{name}\".", error: true);
            return;
        }
        BranchList.Rename(_settings, group, branch, name);
        foreach (var h in _history.Where(h => string.Equals(h.Group, group, StringComparison.OrdinalIgnoreCase) &&
                                              string.Equals(h.Branch, branch, StringComparison.OrdinalIgnoreCase)))
            h.Branch = name;
        _nav.RenameBranch(group, branch, name);
        _activeBranch = name;
        TrySaveSettings();
        SaveHistory();
        RefreshHistoryView();
    }

    private void DeleteBranch(string group, string branch)
    {
        var moved = _history.Where(h => string.Equals(h.Group, group, StringComparison.OrdinalIgnoreCase) &&
                                        string.Equals(h.Branch, branch, StringComparison.OrdinalIgnoreCase)).ToList();
        int index = BranchList.Remove(_settings, group, branch);
        foreach (var h in moved) h.Branch = null;
        _nav.RenameBranch(group, branch, null);
        _activeBranch = null;
        TrySaveSettings();
        SaveHistory();
        RefreshHistoryView();
        ShowToast($"Filial \"{branch}\" excluída. As máquinas continuam em {group}.", icon: "\uE74D",
            actionText: "Desfazer", action: () =>
            {
                BranchList.Insert(_settings, group, index, branch);
                foreach (var h in moved) h.Branch = branch;
                _activeGroup = group;
                _activeBranch = branch;
                _overview = false;
                TrySaveSettings();
                SaveHistory();
                RefreshHistoryView();
            });
    }

    // ───────────────────────── Todas as abas ─────────────────────────

    /// <summary>Lista os clientes (abas) com quantas máquinas têm, último acesso e apps usados.</summary>
    private void BuildClients()
    {
        ClientsPanel.Children.Clear();
        foreach (var g in _settings.Groups.OrderBy(g => g, StringComparer.CurrentCultureIgnoreCase))
        {
            var items = _history.Where(h => string.Equals(h.Group, g, StringComparison.OrdinalIgnoreCase)).ToList();
            var last = items.Where(h => h.LastAccess != default).Select(h => (DateTime?)h.LastAccess).Max();
            int branches = BranchList.Get(_settings, g).Count;
            var detail = items.Count == 0
                ? "Nenhuma máquina ainda"
                : $"{items.Count} {(items.Count == 1 ? "máquina" : "máquinas")}" +
                  (branches > 0 ? $"  ·  {branches} {(branches == 1 ? "filial" : "filiais")}" : "") +
                  (last is { } d ? $"  ·  último acesso {IdFormat.Relative(d)}" : "");

            var avatar = GroupAvatar(g, 40);

            var text = new StackPanel { Margin = new Thickness(14, 0, 10, 0), VerticalAlignment = VerticalAlignment.Center };
            text.Children.Add(new TextBlock { Text = g, ToolTip = g, FontSize = 14.5, FontWeight = FontWeights.SemiBold, TextTrimming = TextTrimming.CharacterEllipsis });
            text.Children.Add(new TextBlock
            {
                Text = detail, FontSize = 12, Margin = new Thickness(0, 2, 0, 0), TextTrimming = TextTrimming.CharacterEllipsis,
                Foreground = (Brush)FindResource("TextDimBrush"),
            });

            var logos = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
            foreach (var app in RemoteApps.All.Where(a => items.Any(h => h.Ids.ContainsKey(a))))
                logos.Children.Add(new Controls.AppLogo
                {
                    App = app, Width = 20, Height = 20, CornerRadius = new CornerRadius(5), Margin = new Thickness(4, 0, 0, 0),
                    ToolTip = $"{items.Count(h => h.Ids.ContainsKey(app))} com {app}",
                });

            var chevron = new TextBlock
            {
                Text = "\uE76C", FontFamily = (FontFamily)FindResource("Icons"), FontSize = 11, Margin = new Thickness(14, 0, 2, 0),
                VerticalAlignment = VerticalAlignment.Center, Foreground = (Brush)FindResource("TextFaintBrush"),
            };

            var grid = new Grid();
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            Grid.SetColumn(text, 1); Grid.SetColumn(logos, 2); Grid.SetColumn(chevron, 3);
            grid.Children.Add(avatar); grid.Children.Add(text); grid.Children.Add(logos); grid.Children.Add(chevron);

            var row = new Button { Style = (Style)FindResource("ClientRow"), Content = grid, ToolTip = $"Abrir {g}" };
            System.Windows.Automation.AutomationProperties.SetName(row, g);
            var group = g;
            row.Click += (_, _) => OpenGroup(group);
            ClientsPanel.Children.Add(row);
        }

        if (_settings.Groups.Count == 0) return;
        var add = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(10, 2, 0, 2) };
        add.Children.Add(new TextBlock
        {
            Text = "\uE710", FontFamily = (FontFamily)FindResource("Icons"), FontSize = 12, VerticalAlignment = VerticalAlignment.Center,
            Foreground = (Brush)FindResource("AccentBrush"),
        });
        add.Children.Add(new TextBlock
        {
            Text = "Novo cliente", Margin = new Thickness(12, 0, 0, 0), FontWeight = FontWeights.SemiBold,
            Foreground = (Brush)FindResource("AccentBrush"),
        });
        var addButton = new Button { Style = (Style)FindResource("ClientRow"), Content = add };
        System.Windows.Automation.AutomationProperties.SetName(addButton, "Novo cliente");
        addButton.Click += (_, _) => OpenTabPopup(addButton, rename: false);
        ClientsPanel.Children.Add(addButton);
    }

    // ───────────────────────── Logo das abas ─────────────────────────

    private Border GroupAvatar(string group, double size) =>
        BuildAvatar(group, GroupLooks.Get(_settings, group), size, GroupLooks.ImagePath(GroupLooks.Get(_settings, group)));

    /// <summary>Quadrado arredondado com a imagem da aba, ou o texto (iniciais/emoji) na cor da aba.</summary>
    private static Border BuildAvatar(string group, GroupLook? look, double size, string? imageFile)
    {
        var color = (Color)ColorConverter.ConvertFromString(GroupLooks.ColorFor(group, look));
        var box = new Border
        {
            Width = size, Height = size, CornerRadius = new CornerRadius(size * 0.28),
            VerticalAlignment = VerticalAlignment.Center, BorderThickness = new Thickness(1),
            BorderBrush = new SolidColorBrush(Color.FromArgb(0x66, color.R, color.G, color.B)),
        };
        if (imageFile != null && LoadImage(imageFile) is { } image)
        {
            box.Background = Brushes.White; // logos com fundo transparente continuam visíveis no tema escuro
            box.Child = new Border
            {
                CornerRadius = new CornerRadius(Math.Max(0, size * 0.28 - 1)),
                Background = new ImageBrush(image) { Stretch = Stretch.UniformToFill },
            };
        }
        else
        {
            box.Background = new SolidColorBrush(Color.FromArgb(0x2E, color.R, color.G, color.B));
            box.Child = new TextBlock
            {
                Text = GroupLooks.SymbolFor(group, look), FontSize = Math.Round(size * 0.37, 1), FontWeight = FontWeights.SemiBold,
                FontFamily = new FontFamily("Segoe UI, Segoe UI Emoji"), Foreground = new SolidColorBrush(color),
                HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center,
            };
        }
        return box;
    }

    private static BitmapSource? LoadImage(string path)
    {
        try
        {
            var bmp = new BitmapImage();
            bmp.BeginInit();
            bmp.CacheOption = BitmapCacheOption.OnLoad;
            bmp.CreateOptions = BitmapCreateOptions.IgnoreImageCache;
            bmp.UriSource = new Uri(path);
            bmp.DecodePixelWidth = 160;
            bmp.EndInit();
            bmp.Freeze();
            return bmp;
        }
        catch { return null; }
    }

    /// <summary>Copia a imagem escolhida para a pasta de dados, reduzida para 160 px.</summary>
    private static string SaveLogo(string source)
    {
        var frame = BitmapFrame.Create(new Uri(source), BitmapCreateOptions.IgnoreColorProfile, BitmapCacheOption.OnLoad);
        BitmapSource bmp = frame;
        double scale = 160.0 / Math.Max(frame.PixelWidth, frame.PixelHeight);
        if (scale < 1) bmp = new TransformedBitmap(frame, new ScaleTransform(scale, scale));
        Directory.CreateDirectory(GroupLooks.LogoFolder);
        var name = GroupLooks.NewImageName();
        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(bmp));
        using var file = File.Create(Path.Combine(GroupLooks.LogoFolder, name));
        encoder.Save(file);
        return name;
    }

    private GroupLook _editLook = new();
    private string? _pendingImage;
    private bool _loadingLook;

    private void LoadLookEditor(string? group)
    {
        _loadingLook = true;
        _editLook = (group != null ? GroupLooks.Get(_settings, group)?.Clone() : null) ?? new GroupLook();
        _pendingImage = null;
        LookSymbolBox.Text = _editLook.Symbol ?? "";
        _loadingLook = false;
        UpdateLookEditor();
    }

    private string? EditImageFile => _pendingImage ?? GroupLooks.ImagePath(_editLook);

    private void UpdateLookEditor()
    {
        var name = TabNameBox.Text.Trim();
        if (name.Length == 0) name = "?";
        LookPreview.Content = BuildAvatar(name, _editLook, 64, EditImageFile);
        bool hasImage = EditImageFile != null;
        LookImageText.Text = hasImage ? "Trocar imagem" : "Escolher imagem";
        LookRemoveImageButton.Visibility = hasImage ? Visibility.Visible : Visibility.Collapsed;
        LookSymbolBox.Tag = $"Letras (ex.: {GroupLooks.Initials(name)})";
        LookSymbolBox.IsEnabled = !hasImage;
        LookSymbolBox.Opacity = hasImage ? 0.45 : 1;

        LookColors.Children.Clear();
        var auto = GroupLooks.AutoColor(name);
        LookColors.Children.Add(ColorSwatch(null, auto, string.IsNullOrEmpty(_editLook.Color)));
        foreach (var hex in GroupLooks.Palette)
            LookColors.Children.Add(ColorSwatch(hex, hex, string.Equals(_editLook.Color, hex, StringComparison.OrdinalIgnoreCase)));
    }

    private Button ColorSwatch(string? value, string show, bool selected)
    {
        var c = (Color)ColorConverter.ConvertFromString(show);
        var dot = new Border
        {
            Width = 20, Height = 20, CornerRadius = new CornerRadius(10),
            Background = new SolidColorBrush(value == null ? Color.FromArgb(0x33, c.R, c.G, c.B) : c),
            BorderBrush = new SolidColorBrush(c), BorderThickness = new Thickness(value == null ? 1.5 : 0),
        };
        if (value == null)
            dot.Child = new TextBlock
            {
                Text = "A", FontSize = 11, FontWeight = FontWeights.Bold, Foreground = new SolidColorBrush(c),
                HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center,
            };
        var ring = new Border
        {
            Width = 28, Height = 28, CornerRadius = new CornerRadius(14), Child = dot,
            BorderThickness = new Thickness(2), Background = Brushes.Transparent,
            BorderBrush = selected ? (Brush)FindResource("TextBrush") : Brushes.Transparent,
        };
        var button = new Button
        {
            Content = ring, Margin = new Thickness(0, 0, 3, 3), Cursor = Cursors.Hand, Focusable = false,
            ToolTip = value == null ? "Cor automática (pelo nome)" : "Usar esta cor",
            Template = new ControlTemplate(typeof(Button)) { VisualTree = new FrameworkElementFactory(typeof(ContentPresenter)) },
        };
        System.Windows.Automation.AutomationProperties.SetName(button, value == null ? "Cor automática" : $"Cor {value}");
        button.Click += (_, _) => { _editLook.Color = value; UpdateLookEditor(); };
        return button;
    }

    private void TabName_Changed(object sender, TextChangedEventArgs e)
    {
        if (TabPopup.IsOpen && !_loadingLook) UpdateLookEditor();
    }

    private void LookSymbol_Changed(object sender, TextChangedEventArgs e)
    {
        if (_loadingLook) return;
        _editLook.Symbol = GroupLooks.ClampSymbol(LookSymbolBox.Text);
        UpdateLookEditor();
    }

    private void LookImage_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new OpenFileDialog
        {
            Title = "Escolher a logo da aba",
            Filter = "Imagens (*.png;*.jpg;*.jpeg;*.bmp;*.gif;*.ico)|*.png;*.jpg;*.jpeg;*.bmp;*.gif;*.ico",
        };
        TabPopup.StaysOpen = true; // o balão não fecha enquanto a janela de arquivos está aberta
        bool ok = dialog.ShowDialog(this) == true;
        TabPopup.StaysOpen = false;
        if (!ok) return;
        if (LoadImage(dialog.FileName) == null) { ShowToast("Não foi possível abrir essa imagem.", error: true); return; }
        _pendingImage = dialog.FileName;
        UpdateLookEditor();
    }

    private void LookRemoveImage_Click(object sender, RoutedEventArgs e)
    {
        _pendingImage = null;
        _editLook.Image = null;
        UpdateLookEditor();
    }

    /// <summary>Grava a aparência editada na aba (já com o nome final).</summary>
    private bool ApplyLook(string group)
    {
        var look = _editLook.Clone();
        look.Symbol = string.IsNullOrWhiteSpace(look.Symbol) ? null : look.Symbol;
        if (_pendingImage != null)
        {
            try { look.Image = SaveLogo(_pendingImage); }
            catch (Exception ex) { ShowToast($"Não foi possível salvar a imagem: {ex.Message}", error: true); return false; }
        }
        GroupLooks.Set(_settings, group, look);
        GroupLooks.CleanUnused(_settings);
        return true;
    }

    // ───────────────────────── Voltar / avançar ─────────────────────────

    private void UpdateNavButtons()
    {
        _nav.Prune(v => v.Group == null || _settings.Groups.Contains(v.Group, StringComparer.OrdinalIgnoreCase));
        NavBackButton.IsEnabled = _nav.CanGoBack;
        NavForwardButton.IsEnabled = _nav.CanGoForward;
        NavBackButton.Opacity = _nav.CanGoBack ? 1 : 0.3;
        NavForwardButton.Opacity = _nav.CanGoForward ? 1 : 0.3;
    }

    private void NavBack_Click(object sender, RoutedEventArgs e) => GoTo(_nav.Back());
    private void NavForward_Click(object sender, RoutedEventArgs e) => GoTo(_nav.Forward());

    private void GoTo(TabView? view)
    {
        if (view is not { } v) return;
        TabsPopup.IsOpen = false;
        _overview = v.Overview;
        _activeGroup = v.Group;
        _activeBranch = v.Group != null ? v.Branch : null;
        if (SearchBox.Text.Length > 0) SearchBox.Text = "";
        else RefreshHistoryView();
    }

    private void Window_PreviewMouseUp(object sender, MouseButtonEventArgs e)
    {
        // Botões laterais do mouse (voltar / avançar).
        if (e.ChangedButton == MouseButton.XButton1) { e.Handled = true; GoTo(_nav.Back()); }
        else if (e.ChangedButton == MouseButton.XButton2) { e.Handled = true; GoTo(_nav.Forward()); }
    }

    private void OpenGroup(string? group)
    {
        _overview = false;
        _activeGroup = group;
        _activeBranch = null;
        if (SearchBox.Text.Length > 0) SearchBox.Text = "";
        else RefreshHistoryView();
    }

    private Button MakeTab(string? group, string label, int count, bool active, bool overview = false)
    {
        var icons = (FontFamily)FindResource("Icons");
        var row = new Grid();
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

        FrameworkElement icon = group != null && !overview
            ? GroupAvatar(group, 22)
            : new TextBlock
            {
                Text = overview ? "\uE8A9" : "\uE81C", FontFamily = icons, FontSize = 13, Width = 22,
                VerticalAlignment = VerticalAlignment.Center,
                Foreground = (Brush)FindResource(active ? "AccentBrush" : "TextDimBrush"),
            };
        var text = new TextBlock
        {
            Text = label, ToolTip = label, Margin = new Thickness(8, 0, 10, 0), TextTrimming = TextTrimming.CharacterEllipsis,
            FontWeight = active ? FontWeights.SemiBold : FontWeights.Normal, VerticalAlignment = VerticalAlignment.Center,
        };
        var right = new TextBlock
        {
            Text = active ? "\uE73E" : count.ToString(),
            FontFamily = active ? icons : new FontFamily("Segoe UI"),
            FontSize = active ? 12 : 12.5, VerticalAlignment = VerticalAlignment.Center,
            Foreground = (Brush)FindResource(active ? "AccentBrush" : "TextFaintBrush"),
        };
        Grid.SetColumn(text, 1);
        Grid.SetColumn(right, 2);
        row.Children.Add(icon);
        row.Children.Add(text);
        row.Children.Add(right);

        var button = new Button
        {
            Style = (Style)FindResource("MenuItemButton"),
            HorizontalContentAlignment = HorizontalAlignment.Stretch,
            Content = row,
            ToolTip = overview ? $"{count} {(count == 1 ? "cliente" : "clientes")}" : $"{count} {(count == 1 ? "acesso" : "acessos")}",
        };
        System.Windows.Automation.AutomationProperties.SetName(button, label);
        button.Click += (_, _) =>
        {
            TabsPopup.IsOpen = false;
            _overview = overview;
            _activeGroup = group;
            _activeBranch = null;
            if (SearchBox.Text.Length > 0) SearchBox.Text = ""; // limpar a busca já atualiza a lista
            else RefreshHistoryView();
        };
        return button;
    }

    private void TabSwitch_Click(object sender, RoutedEventArgs e)
    {
        RebuildTabs();
        TabsPopup.PlacementTarget = TabSwitchButton;
        TabsPopup.HorizontalOffset = -12;
        TabsPopup.IsOpen = true;
    }

    private void TabsPopup_Opened(object? sender, EventArgs e) => TabChevron.Text = "\uE70E";
    private void TabsPopup_Closed(object? sender, EventArgs e) => TabChevron.Text = "\uE70D";

    private void NewTab_Click(object sender, RoutedEventArgs e) => OpenTabPopup(NewTabButton, rename: false);

    private void NewTabFromList_Click(object sender, RoutedEventArgs e)
    {
        TabsPopup.IsOpen = false;
        OpenTabPopup(TabSwitchButton, rename: false);
    }

    private void RefreshHistoryView()
    {
        _view.Refresh();
        UpdateHistoryHeader();
    }

    private string EnsureGroup(string name)
    {
        name = name.Trim();
        var existing = _settings.Groups.FirstOrDefault(g => g.Equals(name, StringComparison.OrdinalIgnoreCase));
        if (existing != null) return existing;
        _settings.Groups.Add(name);
        TrySaveSettings();
        return name;
    }

    private void TabMenu_Click(object sender, RoutedEventArgs e) => OpenTabPopup(TabMenuButton, rename: true);

    private void OpenTabPopup(UIElement target, bool rename)
    {
        _tabRename = rename;
        TabPopupTitle.Text = rename ? "Editar aba" : "Nova aba";
        TabPopupHint.Text = rename
            ? "Mude o nome, a logo e a cor. Ao excluir, as máquinas continuam no Histórico."
            : "Agrupe as máquinas de um cliente, como \"Padaria\".";
        _loadingLook = true;
        TabNameBox.Text = rename ? _activeGroup ?? "" : "";
        LoadLookEditor(rename ? _activeGroup : null);
        TabDeleteButton.Visibility = rename ? Visibility.Visible : Visibility.Collapsed;
        TabPopup.PlacementTarget = target;
        TabPopup.HorizontalOffset = -12;
        TabPopup.IsOpen = true;
    }

    private void TabPopup_Opened(object? sender, EventArgs e)
    {
        TabNameBox.Focus();
        TabNameBox.SelectAll();
    }

    private void TabPopup_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter) { e.Handled = true; SaveTab(); }
        else if (e.Key == Key.Escape) { e.Handled = true; TabPopup.IsOpen = false; }
    }

    private void TabSave_Click(object sender, RoutedEventArgs e) => SaveTab();

    private void SaveTab()
    {
        var name = TabNameBox.Text.Trim();
        if (name.Length == 0) { ShowToast("Dê um nome para a aba.", error: true); return; }

        if (!_tabRename)
        {
            var group = EnsureGroup(name);
            if (!ApplyLook(group)) return;
            _activeGroup = group;
            _activeBranch = null;
            _overview = false;
            TrySaveSettings();
        }
        else if (_activeGroup != null && name != _activeGroup)
        {
            var old = _activeGroup;
            bool clash = _settings.Groups.Any(g => g.Equals(name, StringComparison.OrdinalIgnoreCase) &&
                                                   !g.Equals(old, StringComparison.OrdinalIgnoreCase));
            if (clash) { ShowToast($"Já existe uma aba chamada \"{name}\".", error: true); return; }

            _settings.Groups[_settings.Groups.FindIndex(g => g.Equals(old, StringComparison.OrdinalIgnoreCase))] = name;
            foreach (var h in _history.Where(h => string.Equals(h.Group, old, StringComparison.OrdinalIgnoreCase)))
                h.Group = name;
            _activeGroup = name;
            _activeBranch = null;
            _nav.Rename(old, name);
            GroupLooks.Rename(_settings, old, name);
            BranchList.RenameGroup(_settings, old, name);
            if (!ApplyLook(name)) return;
            TrySaveSettings();
            SaveHistory();
        }
        else if (_activeGroup != null)
        {
            if (!ApplyLook(_activeGroup)) return;
            TrySaveSettings();
        }

        TabPopup.IsOpen = false;
        if (SearchBox.Text.Length > 0) SearchBox.Text = "";
        else RefreshHistoryView();
    }

    private void TabDelete_Click(object sender, RoutedEventArgs e)
    {
        if (_activeGroup is not { } group) return;
        int index = _settings.Groups.FindIndex(g => g.Equals(group, StringComparison.OrdinalIgnoreCase));
        var moved = _history.Where(h => string.Equals(h.Group, group, StringComparison.OrdinalIgnoreCase)).ToList();

        var look = GroupLooks.Get(_settings, group);
        GroupLooks.Set(_settings, group, null);
        var branchList = BranchList.RemoveGroup(_settings, group);
        var branchOf = moved.ToDictionary(h => h, h => h.Branch);
        foreach (var h in moved) { h.Group = null; h.Branch = null; }
        if (index >= 0) _settings.Groups.RemoveAt(index);
        _activeGroup = null;
        _activeBranch = null;
        _overview = _settings.Groups.Count > 0;
        TrySaveSettings();
        SaveHistory();
        TabPopup.IsOpen = false;
        RefreshHistoryView();

        ShowToast($"Aba \"{group}\" excluída. As máquinas continuam no Histórico.", icon: "\uE74D",
            actionText: "Desfazer", action: () =>
            {
                _settings.Groups.Insert(Math.Clamp(index, 0, _settings.Groups.Count), group);
                GroupLooks.Set(_settings, group, look);
                if (branchList != null) _settings.Branches[group] = branchList;
                foreach (var h in moved) { h.Group = group; h.Branch = branchOf[h]; }
                _activeGroup = group;
                _activeBranch = null;
                _overview = false;
                TrySaveSettings();
                SaveHistory();
                RefreshHistoryView();
            });
    }

    // ───────────────────────── Importar / exportar lista ─────────────────────────

    private void ListMenu_Click(object sender, RoutedEventArgs e)
    {
        ListPopup.PlacementTarget = ListMenuButton;
        ListPopup.HorizontalOffset = -(344 - ListMenuButton.ActualWidth) + 12;
        ListPopup.IsOpen = true;
    }

    private void DownloadTemplate_Click(object sender, RoutedEventArgs e)
    {
        ListPopup.IsOpen = false;
        var dialog = new SaveFileDialog
        {
            Title = "Salvar modelo de planilha",
            FileName = "modelo-elo.csv",
            Filter = "Planilha CSV (*.csv)|*.csv",
        };
        if (dialog.ShowDialog(this) != true) return;
        SaveCsv(dialog.FileName, CsvList.Template(), "Modelo salvo. Preencha e use \"Importar lista\".");
    }

    private void ExportList_Click(object sender, RoutedEventArgs e)
    {
        ListPopup.IsOpen = false;
        if (_overview || _activeGroup is not { } group)
        {
            ExportEntries(_history.ToList(), null, $"elo-acessos-{DateTime.Now:yyyy-MM-dd}");
            return;
        }

        var mine = _history.Where(h => string.Equals(h.Group, group, StringComparison.OrdinalIgnoreCase)).ToList();
        var options = new List<MenuEntry>
        {
            new MenuEntry($"Só a aba {group}", () => ExportEntries(mine, new[] { group }, FileSafe(group)),
                          IconKey: "IconUpload", Hint: $"{mine.Count} {(mine.Count == 1 ? "máquina" : "máquinas")}, com a logo e as filiais"),
        };
        if (_activeBranch is { } branch)
        {
            var only = mine.Where(h => string.Equals(h.Branch, branch, StringComparison.OrdinalIgnoreCase)).ToList();
            options.Add(new MenuEntry($"Só a filial {branch}", () => ExportEntries(only, new[] { group }, FileSafe($"{group} - {branch}")),
                                      IconKey: "IconUpload", Hint: $"{only.Count} {(only.Count == 1 ? "máquina" : "máquinas")}"));
        }
        options.Add(new MenuEntry("Todas as abas", () => ExportEntries(_history.ToList(), null, $"elo-acessos-{DateTime.Now:yyyy-MM-dd}"),
                                  IconKey: "IconList", Hint: $"{_history.Count} máquinas"));
        ShowMenu(ListMenuButton, "Exportar", options);
    }

    private static string FileSafe(string name) =>
        string.Concat(name.Select(c => Path.GetInvalidFileNameChars().Contains(c) ? '-' : c)).Trim();

    /// <summary>Pacote .elo (lista + logos e cores das abas) ou planilha .csv (só a lista).</summary>
    private void ExportEntries(List<HistoryEntry> entries, string[]? groups, string fileName)
    {
        var dialog = new SaveFileDialog
        {
            Title = "Exportar acessos",
            FileName = fileName + EloPackage.Extension,
            Filter = "Pacote do Elo, com logos das abas (*.elo)|*.elo|Planilha CSV, só a lista (*.csv)|*.csv",
        };
        if (dialog.ShowDialog(this) != true) return;

        var file = dialog.FileName;
        var message = $"{entries.Count} {(entries.Count == 1 ? "acesso exportado" : "acessos exportados")}.";

        string? packagePassword = null;
        int passwords = EloPackage.CountPasswords(entries);
        if (EloPackage.IsPackage(file) && passwords > 0)
        {
            packagePassword = PasswordPrompt.Ask(this, "Incluir as senhas?",
                $"{passwords} {(passwords == 1 ? "senha salva pode" : "senhas salvas podem")} ir no pacote, protegidas por uma senha " +
                "que você cria agora. Passe essa senha ao colega por outro meio (ligação, pessoalmente), não junto do arquivo.",
                confirm: true, okText: "Incluir senhas", skipText: "Exportar sem senhas");
            if (packagePassword == null) return; // cancelou: não exporta
            if (packagePassword.Length == 0) packagePassword = null;
            else message = message.TrimEnd('.') + $", com {passwords} {(passwords == 1 ? "senha" : "senhas")}.";
        }
        else if (!EloPackage.IsPackage(file) && passwords > 0)
            message += " As senhas não vão no CSV.";

        try
        {
            if (EloPackage.IsPackage(file)) EloPackage.Save(file, entries, _settings, groups, packagePassword);
            else CsvList.Save(file, CsvList.Export(entries));
            ShowToast(message, icon: "\uE73E", actionText: "Mostrar", action: () =>
            {
                try { Process.Start("explorer.exe", $"/select,\"{file}\""); }
                catch (Exception ex) { ShowToast($"Não foi possível abrir: {ex.Message}", error: true); }
            });
        }
        catch (Exception ex)
        {
            ShowToast($"Não foi possível salvar: {ex.Message}", error: true);
        }
    }

    private void SaveCsv(string file, string content, string message)
    {
        try
        {
            CsvList.Save(file, content);
            ShowToast(message, icon: "\uE73E", actionText: "Abrir", action: () =>
            {
                try { Process.Start(new ProcessStartInfo(file) { UseShellExecute = true }); }
                catch (Exception ex) { ShowToast($"Não foi possível abrir: {ex.Message}", error: true); }
            });
        }
        catch (Exception ex)
        {
            ShowToast($"Não foi possível salvar: {ex.Message}", error: true);
        }
    }

    private void ImportList_Click(object sender, RoutedEventArgs e)
    {
        ListPopup.IsOpen = false;
        var dialog = new OpenFileDialog
        {
            Title = "Importar lista de acessos",
            Filter = "Lista do Elo (*.elo;*.csv)|*.elo;*.csv;*.txt|Todos os arquivos (*.*)|*.*",
        };
        if (dialog.ShowDialog(this) == true) ImportFile(dialog.FileName);
    }

    /// <summary>Arrastar um .elo ou .csv para a janela importa.</summary>
    private void Window_DragOver(object sender, DragEventArgs e)
    {
        e.Effects = DroppedFile(e) != null ? DragDropEffects.Copy : DragDropEffects.None;
        e.Handled = true;
    }

    private void Window_Drop(object sender, DragEventArgs e)
    {
        if (DroppedFile(e) is { } file) ImportFile(file);
    }

    private static string? DroppedFile(DragEventArgs e) =>
        (e.Data.GetData(DataFormats.FileDrop) as string[])?.FirstOrDefault(f =>
            f.EndsWith(".elo", StringComparison.OrdinalIgnoreCase) || f.EndsWith(".csv", StringComparison.OrdinalIgnoreCase));

    /// <summary>Importa um pacote .elo (abas com logo) ou uma planilha .csv.</summary>
    public void ImportFile(string file)
    {
        CsvList.ParseResult result;
        EloPackage.Content? package = null;
        try
        {
            if (EloPackage.IsPackage(file))
            {
                package = EloPackage.Load(file);
                result = CsvList.Parse(package.Csv);
            }
            else result = CsvList.Parse(CsvList.Load(file));
        }
        catch (Exception ex) { ShowToast($"Não foi possível ler o arquivo: {ex.Message}", error: true); return; }

        // Pacote com senhas: pergunta antes de importar. Cancelar não importa nada.
        List<EloPackage.SavedPassword>? passwords = null;
        if (package is { HasPasswords: true })
        {
            var text = "Este pacote tem senhas protegidas. Digite a senha do pacote que quem enviou passou para você.";
            while (true)
            {
                var pw = PasswordPrompt.Ask(this, "Senha do pacote", text, confirm: false, okText: "Abrir senhas",
                                                skipText: "Importar sem senhas");
                if (pw == null) { ShowToast("Importação cancelada. Nada foi alterado."); return; }
                if (pw.Length == 0) break;
                try { passwords = package.UnlockPasswords(pw); break; }
                catch (System.Security.Cryptography.CryptographicException)
                {
                    text = "Senha incorreta. Tente de novo, importe sem as senhas ou cancele.";
                }
            }
        }

        if (package != null && result.Rows.Count > 0)
        {
            EloPackage.ApplyTabs(_settings, package, EnsureGroup);
            TrySaveSettings();
        }
        var (added, updated) = CsvList.Merge(_history, result.Rows, EnsureGroup, MostUsedApp(),
                                             (g, b) => BranchList.Ensure(_settings, g, b));
        TrySaveSettings();

        int unlocked = 0;
        if (passwords != null)
        {
            unlocked = EloPackage.ApplyPasswords(_history, passwords);
            if (unlocked > 0) SaveHistory();
        }

        if (added + updated > 0)
        {
            SaveHistory();
            // Pacote de uma aba só: abre a aba importada.
            var tabs = result.Rows.Select(r => r.Group).Where(g => g != null).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
            if (tabs.Count == 1) GoTo(new TabView(false, EnsureGroup(tabs[0]!)));
            else RefreshHistoryView();
        }

        var summary = $"{added} {(added == 1 ? "acesso importado" : "acessos importados")}" +
                      (updated > 0 ? $", {updated} atualizado{(updated == 1 ? "" : "s")}" : "") +
                      (unlocked > 0 ? $", {unlocked} {(unlocked == 1 ? "senha" : "senhas")}" : "") +
                      (result.Errors.Count > 0 ? $", {result.Errors.Count} com erro" : "") + ".";
        ShowToast(summary, error: added + updated == 0, icon: added + updated > 0 ? "\uE73E" : null);

        if (result.Errors.Count > 0)
        {
            var shown = result.Errors.Take(15).ToList();
            if (result.Errors.Count > shown.Count) shown.Add($"... e mais {result.Errors.Count - shown.Count}.");
            MessageBox.Show(this, "Estas linhas não foram importadas:\n\n" + string.Join("\n", shown) +
                            "\n\nColunas: aba;nome;id;aplicativo;anydesk;rustdesk;teamviewer;rdp.\n" +
                            "Cada linha precisa de pelo menos um ID.",
                            "Importar lista", MessageBoxButton.OK, MessageBoxImage.Warning);
        }
    }

    // ───────────────────────── Importar do AnyDesk / RustDesk ─────────────────────────

    private void ImportFromApps_Click(object sender, RoutedEventArgs e)
    {
        ListPopup.IsOpen = false;
        var window = new ImporterWindow(new HostImportTarget(this), standalone: false) { Owner = this };
        window.ShowDialog();
    }

    /// <summary>Importador aberto pelo menu: grava direto no histórico desta janela.</summary>
    private sealed class HostImportTarget(MainWindow w) : IImportTarget
    {
        public IReadOnlyCollection<string> ExistingIds => w._history.SelectMany(h => h.AllIds).ToList();
        public IReadOnlyList<string> Groups => w._settings.Groups;

        public ImportSession.Summary Apply(IReadOnlyList<(LocalScan.Found Found, string Name, string? Group)> items)
        {
            var summary = ImportSession.Apply(w._history, w._settings.Groups, items);
            w.SaveHistory();
            w.TrySaveSettings();
            w.RefreshHistoryView();
            if (summary.Added > 0)
                w.ShowToast($"{summary.Added} {(summary.Added == 1 ? "máquina importada" : "máquinas importadas")}.", icon: "\uE73E");
            return summary;
        }
    }

    // ───────────────────────── Balão de edição ─────────────────────────

    private void OpenEditPopup(HistoryEntry h, UIElement target)
    {
        _editing = h;
        _editGroup = h.Group;
        _editBranch = h.Branch;
        EditSubtitle.Text = $"{h.DisplayId}  ·  {h.AppName}";
        EditNameBox.Text = h.Name;
        foreach (var (app, box) in EditIdBoxes) box.Text = h.IdFor(app) is { } id ? IdFormat.Pretty(id) : "";
        foreach (var (app, box) in EditPassBoxes) box.Password = h.PasswordFor(app) ?? "";
        EditNewGroupBox.Text = "";
        BuildEditGroups();
        EditPopup.PlacementTarget = target;
        // Alinha a borda direita do balão (330 + margens de 12) com o botão.
        EditPopup.HorizontalOffset = -(414 - ((FrameworkElement)target).ActualWidth) + 12;
        EditPopup.IsOpen = true;
    }

    private void BuildEditGroups()
    {
        EditGroupsPanel.Children.Clear();
        foreach (var g in _settings.Groups.Cast<string?>().Prepend(null))
        {
            bool active = string.Equals(g, _editGroup, StringComparison.OrdinalIgnoreCase);
            var chip = new Button
            {
                Style = (Style)FindResource("TabChip"),
                Tag = active ? "active" : null,
                Padding = new Thickness(11, 4, 11, 4),
                FontSize = 12,
                Content = g ?? "Sem aba",
            };
            chip.Click += (_, _) =>
            {
                if (!string.Equals(_editGroup, g, StringComparison.OrdinalIgnoreCase)) _editBranch = null;
                _editGroup = g;
                EditNewGroupBox.Text = "";
                BuildEditGroups();
            };
            EditGroupsPanel.Children.Add(chip);
        }

        // Filial: só para quem está numa aba.
        EditBranchSection.Visibility = _editGroup != null ? Visibility.Visible : Visibility.Collapsed;
        EditBranchesPanel.Children.Clear();
        EditNewBranchBox.Text = "";
        if (_editGroup == null) return;
        foreach (var b in BranchList.Get(_settings, _editGroup).Cast<string?>().Prepend(null))
        {
            var chip = new Button
            {
                Style = (Style)FindResource("TabChip"),
                Tag = string.Equals(b, _editBranch, StringComparison.OrdinalIgnoreCase) ? "active" : null,
                Padding = new Thickness(11, 4, 11, 4), FontSize = 12, Content = b ?? "Sem filial",
            };
            chip.Click += (_, _) => { _editBranch = b; BuildEditGroups(); };
            EditBranchesPanel.Children.Add(chip);
        }
    }

    private void EditPopup_Opened(object? sender, EventArgs e)
    {
        EditNameBox.Focus();
        EditNameBox.SelectAll();
    }

    private void EditPopup_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter) { e.Handled = true; SaveEdit(); }
        else if (e.Key == Key.Escape) { e.Handled = true; EditPopup.IsOpen = false; }
    }

    private void EditSave_Click(object sender, RoutedEventArgs e) => SaveEdit();
    private void EditCancel_Click(object sender, RoutedEventArgs e) => EditPopup.IsOpen = false;

    private (RemoteApp App, TextBox Box)[] EditIdBoxes => new[]
    {
        (RemoteApp.AnyDesk, EditIdAny), (RemoteApp.RustDesk, EditIdRust),
        (RemoteApp.TeamViewer, EditIdTv), (RemoteApp.RDP, EditIdRdp),
    };

    private (RemoteApp App, PasswordBox Box)[] EditPassBoxes => new[]
    {
        (RemoteApp.AnyDesk, EditPassAny), (RemoteApp.RustDesk, EditPassRust), (RemoteApp.TeamViewer, EditPassTv),
    };

    private void EditPass_Changed(object sender, RoutedEventArgs e)
    {
        if (sender is PasswordBox { Tag: TextBlock hint } box)
            hint.Visibility = box.Password.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
    }

    private void SaveEdit()
    {
        if (_editing is not { } h) return;

        var ids = new Dictionary<RemoteApp, string>();
        foreach (var (app, box) in EditIdBoxes)
        {
            var id = IdFormat.Normalize(box.Text);
            if (id.Length == 0) continue;
            if (!IdFormat.IsValid(id))
            {
                ShowToast($"ID do {app} inválido.", error: true);
                box.Focus(); box.SelectAll();
                return;
            }
            if (_history.FirstOrDefault(o => o != h && o.HasId(id)) is { } other)
            {
                ShowToast($"O ID {IdFormat.Pretty(id)} já está em {other.DisplayName}.", error: true);
                box.Focus(); box.SelectAll();
                return;
            }
            ids[app] = id;
        }
        if (ids.Count == 0)
        {
            ShowToast("Informe pelo menos um ID.", error: true);
            EditIdBoxes[0].Box.Focus();
            return;
        }
        bool idsChanged = ids.Count != h.Ids.Count || ids.Any(kv => h.IdFor(kv.Key) != kv.Value);
        if (idsChanged)
        {
            h.SetIds(ids);
            h.Confirmed = true;
        }
        foreach (var (app, box) in EditPassBoxes)
        {
            var pw = ids.ContainsKey(app) ? box.Password : "";
            if (pw != (h.PasswordFor(app) ?? "")) h.SetPassword(app, pw);
        }

        var newGroup = EditNewGroupBox.Text.Trim();
        if (newGroup.Length > 0 && !string.Equals(newGroup, _editGroup, StringComparison.OrdinalIgnoreCase))
        {
            _editGroup = EnsureGroup(newGroup);
            _editBranch = null;
        }
        var newBranch = EditNewBranchBox.Text.Trim();
        if (_editGroup != null && newBranch.Length > 0)
        {
            _editBranch = BranchList.Ensure(_settings, _editGroup, newBranch);
            TrySaveSettings();
        }

        h.Name = EditNameBox.Text.Trim();
        h.Group = _editGroup;
        h.Branch = _editGroup != null ? _editBranch : null;
        SaveHistory();
        EditPopup.IsOpen = false;
        RefreshHistoryView();
        if (IdFormat.Normalize(IdBox.Text).Equals(h.RemoteId, StringComparison.OrdinalIgnoreCase))
        {
            NameBox.Text = h.Name;
            _autoName = h.Name;
            UpdateRecommendation();
        }
        ShowToast(h.Group == null ? $"{h.DisplayName} atualizado." : $"{h.DisplayName} salvo em {h.GroupLabel}.",
                  icon: "\uE73E");
    }

    private void SaveHistory()
    {
        try { Storage.SaveHistory(_history); }
        catch (Exception ex) { ShowToast($"Falha ao salvar o histórico: {ex.Message}", error: true); }
        UpdateHistoryHeader();
    }

    private static bool IsInsideButton(DependencyObject? d)
    {
        while (d != null)
        {
            if (d is ButtonBase) return true;
            if (d is ListBoxItem) return false;
            d = d is Visual or System.Windows.Media.Media3D.Visual3D
                ? VisualTreeHelper.GetParent(d)
                : LogicalTreeHelper.GetParent(d);
        }
        return false;
    }

    private void HistoryItem_Click(object sender, MouseButtonEventArgs e)
    {
        if (IsInsideButton(e.OriginalSource as DependencyObject)) return;
        if (sender is ListBoxItem { DataContext: HistoryEntry h })
            FillForm(h.RemoteId, keepName: false, name: h.Name);
    }

    private void HistoryItem_DoubleClick(object sender, MouseButtonEventArgs e)
    {
        if (IsInsideButton(e.OriginalSource as DependencyObject)) return;
        if (sender is ListBoxItem { DataContext: HistoryEntry h })
            Connect(new Attempt(h.RemoteId, h.Name, null, h.App));
    }

    private static HistoryEntry? EntryOf(object sender) => (sender as FrameworkElement)?.Tag as HistoryEntry;

    private void RowApp_Click(object sender, RoutedEventArgs e)
    {
        if (EntryOf(sender) is { } h && AppOf(sender) is { } app) ConnectEntry(h, app);
    }

    private void RowCopy_Click(object sender, RoutedEventArgs e)
    {
        if (EntryOf(sender) is { } h) CopyEntry(h);
    }

    private void RowEdit_Click(object sender, RoutedEventArgs e)
    {
        if (EntryOf(sender) is { } h) OpenEditPopup(h, (UIElement)sender);
    }

    private void RowDelete_Click(object sender, RoutedEventArgs e)
    {
        if (EntryOf(sender) is { } h) DeleteEntry(h);
    }

    /// <summary>Menu ⋮ dos blocos: conectar, copiar, editar e remover.</summary>
    private void RowMenu_Click(object sender, RoutedEventArgs e)
    {
        if (EntryOf(sender) is not { } h) return;
        var target = (FrameworkElement)sender;
        var items = new List<MenuEntry>();
        var apps = h.IsMulti ? h.Ids.Keys.OrderBy(a => a).ToArray()
                 : h.IsAddress ? new[] { RemoteApp.RDP } : RemoteApps.ById;
        foreach (var app in apps)
            items.Add(new MenuEntry($"Conectar com {app}", () => ConnectEntry(h, app), Checked: h.App == app,
                                    IconKey: "IconMonitor", Color: BrushFor(app),
                                    Hint: h.IdFor(app) is { } id ? IdFormat.Pretty(id) : null));
        items.Add(MenuEntry.Separator);
        items.Add(new MenuEntry("Copiar ID", () => CopyEntry(h), IconKey: "IconCopy"));
        items.Add(new MenuEntry("Editar nome e aba", () => OpenEditPopup(h, target), IconKey: "IconEdit"));
        items.Add(new MenuEntry("Remover", () => DeleteEntry(h), IconKey: "IconDelete", Danger: true));
        ShowMenu(target, h.DisplayName, items);
    }

    private void ConnectEntry(HistoryEntry h, RemoteApp app) =>
        Connect(new Attempt(h.IdFor(app) ?? h.RemoteId, h.Name, null, app));

    /// <summary>Clique num dos IDs de um perfil: passa a usar esse ID.</summary>
    private void RowSwitchId_Click(object sender, RoutedEventArgs e)
    {
        if ((sender as FrameworkElement)?.Tag is not IdLink link) return;
        link.Entry.Select(link.App);
        SaveHistory();
        FillForm(link.Id, keepName: false, name: link.Entry.Name);
    }

    private void CopyEntry(HistoryEntry h)
    {
        try
        {
            Clipboard.SetText(h.RemoteId);
            _dismissedClip = h.RemoteId;
            ShowToast($"ID {h.DisplayId} copiado.", icon: "\uE8C8");
        }
        catch { ShowToast("Não foi possível copiar.", error: true); }
    }

    private void DeleteEntry(HistoryEntry h)
    {
        _lastRemoved = (h, _history.IndexOf(h));
        _history.Remove(h);
        SaveHistory();
        UpdateRecommendation();
        ShowToast($"{h.DisplayName} removido.", icon: "\uE74D", actionText: "Desfazer", action: () =>
        {
            if (_lastRemoved is not { } r) return;
            _history.Insert(Math.Min(r.Index, _history.Count), r.Entry);
            _lastRemoved = null;
            SaveHistory();
            UpdateRecommendation();
        });
    }

    // ───────────────────────── Organizar: exibição e ordem ─────────────────────────

    private sealed record MenuEntry(string Text, Action? Action, bool Checked = false, string? IconKey = null,
                                    Brush? Color = null, bool Danger = false, string? Hint = null)
    {
        public static readonly MenuEntry Separator = new("-", null);
    }

    private void ShowMenu(FrameworkElement target, string title, IEnumerable<MenuEntry> items)
    {
        MenuTitle.Text = title.ToUpperInvariant();
        MenuPanel.Children.Clear();
        foreach (var item in items)
        {
            if (item == MenuEntry.Separator)
            {
                MenuPanel.Children.Add(new Border { Height = 1, Margin = new Thickness(6, 4, 6, 4),
                                                    Background = (Brush)FindResource("LineBrush") });
                continue;
            }

            var color = item.Danger ? (Brush)FindResource("DangerBrush")
                      : item.Color ?? (Brush)FindResource(item.Checked ? "AccentBrush" : "TextDimBrush");
            var row = new Grid();
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(26) });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            if (item.IconKey != null)
                row.Children.Add(new System.Windows.Shapes.Path
                {
                    Data = (Geometry)FindResource(item.IconKey), Width = 15, Height = 15, Stretch = Stretch.Uniform,
                    Fill = color, HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Center,
                });
            var label = new StackPanel { Margin = new Thickness(6, 0, 8, 0), VerticalAlignment = VerticalAlignment.Center };
            label.Children.Add(new TextBlock
            {
                Text = item.Text, TextTrimming = TextTrimming.CharacterEllipsis,
                FontWeight = item.Checked ? FontWeights.SemiBold : FontWeights.Normal,
                Foreground = item.Danger ? color : (Brush)FindResource("TextBrush"),
            });
            if (item.Hint != null)
                label.Children.Add(new TextBlock { Text = item.Hint, FontSize = 11.5, Foreground = (Brush)FindResource("TextDimBrush") });
            Grid.SetColumn(label, 1);
            row.Children.Add(label);
            if (item.Checked)
            {
                var check = new System.Windows.Shapes.Path
                {
                    Data = (Geometry)FindResource("IconCheck"), Width = 13, Height = 13, Stretch = Stretch.Uniform,
                    Fill = (Brush)FindResource("AccentBrush"), VerticalAlignment = VerticalAlignment.Center,
                };
                Grid.SetColumn(check, 2);
                row.Children.Add(check);
            }

            var button = new Button
            {
                Style = (Style)FindResource("MenuItemButton"),
                HorizontalContentAlignment = HorizontalAlignment.Stretch,
                Content = row,
            };
            System.Windows.Automation.AutomationProperties.SetName(button, item.Text);
            var action = item.Action;
            button.Click += (_, _) => { MenuPopup.IsOpen = false; action?.Invoke(); };
            MenuPanel.Children.Add(button);
        }

        MenuPopup.PlacementTarget = target;
        MenuPopup.HorizontalOffset = -(288 - target.ActualWidth) + 12;
        MenuPopup.IsOpen = true;
    }

    private void ViewMenu_Click(object sender, RoutedEventArgs e) => ShowMenu(ViewButton, "Exibição", new[]
    {
        new MenuEntry("Lista", () => SetViewMode("lista"), _settings.ViewMode == "lista", "IconList",
                      Hint: "Detalhes e atalhos de cada app"),
        new MenuEntry("Blocos grandes", () => SetViewMode("grandes"), _settings.ViewMode == "grandes", "IconGrid",
                      Hint: "Cartões com a cor do aplicativo"),
        new MenuEntry("Blocos pequenos", () => SetViewMode("pequenos"), _settings.ViewMode == "pequenos", "IconModule",
                      Hint: "Mais máquinas na tela"),
    });

    private void SortMenu_Click(object sender, RoutedEventArgs e) => ShowMenu(SortButton, "Ordenar por", new[]
    {
        new MenuEntry("Mais recentes", () => SetSort("recentes"), _settings.SortMode == "recentes"),
        new MenuEntry("Nome (A–Z)", () => SetSort("nome"), _settings.SortMode == "nome"),
        new MenuEntry("Aplicativo", () => SetSort("app"), _settings.SortMode == "app"),
        new MenuEntry("Mais acessados", () => SetSort("acessos"), _settings.SortMode == "acessos"),
    });

    private void SetViewMode(string mode)
    {
        _settings.ViewMode = mode;
        TrySaveSettings();
        ApplyViewMode();
    }

    private void SetSort(string mode)
    {
        _settings.SortMode = mode;
        TrySaveSettings();
        ApplySort();
        UpdateHistoryHeader();
    }

    private void ApplyViewMode()
    {
        var (template, panel, container, icon) = _settings.ViewMode switch
        {
            "grandes" => ("HistoryTileLarge", "WrapItems", "HistoryTileContainer", "IconGrid"),
            "pequenos" => ("HistoryTileSmall", "WrapItems", "HistoryTileContainer", "IconModule"),
            _ => ("HistoryItem", "StackItems", "HistoryItemContainer", "IconList"),
        };
        HistoryList.ItemTemplate = (DataTemplate)FindResource(template);
        HistoryList.ItemsPanel = (ItemsPanelTemplate)FindResource(panel);
        HistoryList.ItemContainerStyle = (Style)FindResource(container);
        ViewIcon.Data = (Geometry)FindResource(icon);
    }

    private void ApplySort()
    {
        using (_view.DeferRefresh())
        {
            _view.SortDescriptions.Clear();
            switch (_settings.SortMode)
            {
                case "nome":
                    _view.SortDescriptions.Add(new SortDescription(nameof(HistoryEntry.DisplayName), ListSortDirection.Ascending));
                    break;
                case "app":
                    _view.SortDescriptions.Add(new SortDescription(nameof(HistoryEntry.App), ListSortDirection.Ascending));
                    _view.SortDescriptions.Add(new SortDescription(nameof(HistoryEntry.DisplayName), ListSortDirection.Ascending));
                    break;
                case "acessos":
                    _view.SortDescriptions.Add(new SortDescription(nameof(HistoryEntry.Count), ListSortDirection.Descending));
                    _view.SortDescriptions.Add(new SortDescription(nameof(HistoryEntry.LastAccess), ListSortDirection.Descending));
                    _view.SortDescriptions.Add(new SortDescription(nameof(HistoryEntry.DisplayName), ListSortDirection.Ascending));
                    break;
                default:
                    _view.SortDescriptions.Add(new SortDescription(nameof(HistoryEntry.LastAccess), ListSortDirection.Descending));
                    // Importadas (sem data) ficam em ordem de nome.
                    _view.SortDescriptions.Add(new SortDescription(nameof(HistoryEntry.DisplayName), ListSortDirection.Ascending));
                    break;
            }
        }
    }

    // ───────────────────────── Executáveis ─────────────────────────

    private void DetectApps()
    {
        foreach (var app in RemoteApps.ById)
        {
            var current = _settings.GetPath(app);
            if (string.IsNullOrEmpty(current) || !File.Exists(current))
                _settings.SetPath(app, RemoteLauncher.Detect(app));
            AppIcons.SetPath(app, _settings.GetPath(app));
        }
        TrySaveSettings();
        UpdateFooter();
    }

    private void SetPath(RemoteApp app, string path)
    {
        _settings.SetPath(app, path);
        AppIcons.SetPath(app, path);
        TrySaveSettings();
        UpdateFooter();
    }

    private void TrySaveSettings()
    {
        try { Storage.SaveSettings(_settings); } catch { }
    }

    private void UpdateFooter()
    {
        SetStatus(AnyStatus, AnyStatusDot, AnyStatusText, RemoteApp.AnyDesk);
        SetStatus(RustStatus, RustStatusDot, RustStatusText, RemoteApp.RustDesk);
        SetStatus(TvStatus, TvStatusDot, TvStatusText, RemoteApp.TeamViewer);
        SetStatus(RdpStatus, RdpStatusDot, RdpStatusText, RemoteApp.RDP);
    }

    private void SetStatus(Button button, System.Windows.Shapes.Ellipse dot, TextBlock text, RemoteApp app)
    {
        var path = _settings.GetPath(app);
        bool ok = IsAvailable(app);
        dot.Fill = (Brush)FindResource(ok ? "SuccessBrush" : "DangerBrush");
        text.Text = ok ? $"{app} pronto" : $"{app} não encontrado";
        button.IsHitTestVisible = app != RemoteApp.RDP;
        button.ToolTip = app == RemoteApp.RDP
            ? "Área de Trabalho Remota do Windows (mstsc)"
            : ok ? $"{path}\nClique para escolher outro executável." : "Clique para localizar o executável.";
    }

    private void Status_Click(object sender, RoutedEventArgs e)
    {
        if (AppOf(sender) is not { } app || app == RemoteApp.RDP) return;
        var path = BrowseExecutable(app);
        if (path == null) return;
        SetPath(app, path);
        ShowToast($"{app} configurado.", icon: "\uE73E");
    }

    private string? BrowseExecutable(RemoteApp app)
    {
        var dialog = new OpenFileDialog
        {
            Title = $"Localize o executável do {app}",
            Filter = $"{app} (*.exe)|*.exe",
            FileName = app switch
            {
                RemoteApp.AnyDesk => "AnyDesk.exe",
                RemoteApp.RustDesk => "rustdesk.exe",
                _ => "TeamViewer.exe",
            },
        };
        return dialog.ShowDialog(this) == true ? dialog.FileName : null;
    }

    private void OpenData_Click(object sender, RoutedEventArgs e)
    {
        Directory.CreateDirectory(Storage.Folder);
        Process.Start(new ProcessStartInfo("explorer.exe", $"\"{Storage.Folder}\"") { UseShellExecute = true });
    }

    // ───────────────────────── Toast ─────────────────────────

    private void ShowToast(string message, bool error = false, string? icon = null,
                           string? actionText = null, Action? action = null)
    {
        ToastText.Text = message;
        ToastIcon.Text = icon ?? (error ? "\uE783" : "\uE946");
        ToastIcon.Foreground = (Brush)FindResource(error ? "DangerBrush" : "AccentBrush");
        _toastAction = action;
        ToastAction.Content = actionText;
        ToastAction.Visibility = action != null ? Visibility.Visible : Visibility.Collapsed;

        Toast.Visibility = Visibility.Visible;
        Toast.BeginAnimation(OpacityProperty, new DoubleAnimation(1, TimeSpan.FromMilliseconds(160)));
        _toastTimer.Stop();
        _toastTimer.Start();
    }

    private void HideToast()
    {
        _toastTimer.Stop();
        var fade = new DoubleAnimation(0, TimeSpan.FromMilliseconds(220));
        fade.Completed += (_, _) => { if (Toast.Opacity == 0) Toast.Visibility = Visibility.Collapsed; };
        Toast.BeginAnimation(OpacityProperty, fade);
    }

    private void ToastAction_Click(object sender, RoutedEventArgs e)
    {
        var action = _toastAction;
        _toastAction = null;
        HideToast();
        action?.Invoke();
    }

    // ───────────────────────── Janela ─────────────────────────

    private void Minimize_Click(object sender, RoutedEventArgs e) => WindowState = WindowState.Minimized;

    private void Maximize_Click(object sender, RoutedEventArgs e) =>
        WindowState = WindowState == WindowState.Maximized ? WindowState.Normal : WindowState.Maximized;

    private void Close_Click(object sender, RoutedEventArgs e) => Close();

    private void OnStateChanged()
    {
        bool max = WindowState == WindowState.Maximized;
        RootBorder.Margin = max ? new Thickness(7) : new Thickness(0);
        RootBorder.BorderThickness = max ? new Thickness(0) : new Thickness(1);
        MaxButton.Content = max ? "\uE923" : "\uE922";
    }

    // ───────────────────────── Util ─────────────────────────

    private Brush BrushFor(RemoteApp app) => (Brush)FindResource(app switch
    {
        RemoteApp.AnyDesk => "AnyBrush",
        RemoteApp.RustDesk => "RustBrush",
        RemoteApp.TeamViewer => "TvBrush",
        _ => "RdpBrush",
    });
}
