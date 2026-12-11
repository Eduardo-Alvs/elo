using System.Collections.ObjectModel;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Presenters;
using Avalonia.Controls.Shapes;
using Path = Avalonia.Controls.Shapes.Path;
using Avalonia.Controls.Templates;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Platform.Storage;
using Avalonia.Threading;
using Avalonia.VisualTree;
using AcessoRemoto.Controls;
using AcessoRemoto.Models;
using AcessoRemoto.Services;

namespace AcessoRemoto;

public partial class MainWindow : Window
{
    private readonly ObservableCollection<HistoryEntry> _history;
    private readonly ObservableCollection<HistoryEntry> _visible = new();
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

    private string? _activeGroup;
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

        _settings = Storage.LoadSettings();
        _history = new ObservableCollection<HistoryEntry>(Storage.LoadHistory().OrderByDescending(h => h.LastAccess));
        HistoryList.ItemsSource = _visible;

        foreach (var g in _history.Select(h => h.Group).OfType<string>().Distinct(StringComparer.OrdinalIgnoreCase))
            if (!_settings.Groups.Contains(g, StringComparer.OrdinalIgnoreCase)) _settings.Groups.Add(g);

        _overview = _settings.Groups.Count > 0;

        DetectApps();
        ApplyViewMode();
        RefreshHistoryView();
        UpdateRecommendation();

        _toastTimer.Tick += (_, _) => HideToast();
        _clockTimer.Tick += (_, _) => { foreach (var h in _history) h.RefreshTime(); };
        _clockTimer.Start();

        Opened += (_, _) => { IdBox.Focus(); CheckClipboard(); };
        Activated += (_, _) => CheckClipboard();
        AddHandler(KeyDownEvent, Window_KeyDown, RoutingStrategies.Tunnel);
        AddHandler(PointerReleasedEvent, Window_PointerReleased, RoutingStrategies.Tunnel);
        // Arrastar um .elo ou .csv para a janela importa.
        DragDrop.SetAllowDrop(this, true);
        AddHandler(DragDrop.DragOverEvent, (_, e) => e.DragEffects = DroppedFile(e) != null ? DragDropEffects.Copy : DragDropEffects.None);
        AddHandler(DragDrop.DropEvent, (_, e) => { if (DroppedFile(e) is { } f) ImportFile(f); });
    }

#pragma warning disable CS0618 // API de arrastar do Avalonia 11
    private static string? DroppedFile(DragEventArgs e) =>
        e.Data.GetFiles()?.Select(f => f.TryGetLocalPath()).FirstOrDefault(p => p != null &&
            (p.EndsWith(".elo", StringComparison.OrdinalIgnoreCase) || p.EndsWith(".csv", StringComparison.OrdinalIgnoreCase)));
#pragma warning restore CS0618

    // ───────────────────────── Captura (--screenshot) ─────────────────────────

    public void SetViewModeForCapture(string mode)
    {
        _settings.ViewMode = mode;
        ApplyViewMode();
    }

    public void FillIdForCapture(string id) => FillForm(IdFormat.Normalize(id), keepName: false);

    public void OpenTabForCapture(string group) => OpenGroup(group);

    // ───────────────────────── Conexão ─────────────────────────

    private void AppButton_Click(object? sender, RoutedEventArgs e)
    {
        if (AppOf(sender) is { } app) ConnectFromForm(app);
    }

    private static RemoteApp? AppOf(object? sender)
    {
        var raw = (sender as Button)?.CommandParameter ?? (sender as Control)?.Tag;
        return raw is string s && Enum.TryParse<RemoteApp>(s, out var app) ? app : null;
    }

    private void ConnectFromForm(RemoteApp app)
    {
        var id = IdFormat.Normalize(IdBox.Text ?? "");
        if (!IdFormat.IsValid(id))
        {
            ShowToast(id.Length == 0 ? "Informe o ID ou o endereço do cliente." : "ID inválido. Use apenas letras, números, @ . _ : -",
                      error: true);
            IdBox.Focus();
            IdBox.SelectAll();
            return;
        }
        var password = string.IsNullOrEmpty(PasswordBox.Text) ? null : PasswordBox.Text;
        Connect(new Attempt(id, (NameBox.Text ?? "").Trim(), password, app));
    }

    private async void Connect(Attempt attempt)
    {
        var exe = await EnsureExecutable(attempt.App);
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
            ShowToast(attempt.App == RemoteApp.RDP
                ? "RDP precisa de um IP ou nome de rede (ex.: 192.168.0.10). Tentando mesmo assim."
                : $"Isso parece um endereço de rede; o {attempt.App} usa ID. Tentando mesmo assim.", error: true);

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
            if (_activeGroup != null && Search.Length == 0)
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
        RefreshHistoryView();
        ShowAttemptBanner(attempt, entry);
        UpdateRecommendation();

        if (attempt.App == RemoteApp.TeamViewer)
        {
            // O TeamViewer para Linux pode ignorar o ID da linha de comando: deixa o ID pronto para colar.
            await SetClipboard(attempt.Id);
            ShowToast("ID copiado. Se o TeamViewer não conectar sozinho, cole o ID nele (Ctrl+V).", icon: "IconInfo");
        }
        else if (attempt.App == RemoteApp.RDP && attempt.Password != null)
        {
            ShowToast("No RDP, usuário e senha são digitados na janela de conexão.");
        }
        else if (savedPassword)
        {
            ShowToast($"Usando a senha salva do {attempt.App}.", icon: "IconCheck");
        }
    }

    private async Task<string?> EnsureExecutable(RemoteApp app)
    {
        var path = _settings.GetPath(app);
        if (!string.IsNullOrEmpty(path) && File.Exists(path)) return path;

        path = RemoteLauncher.Detect(app);
        if (path == null)
        {
            if (app == RemoteApp.RDP)
            {
                ShowToast("Nenhum cliente RDP encontrado. Instale o Remmina (ex.: sudo apt install remmina).", error: true);
                return null;
            }
            ShowToast($"{app} não encontrado neste computador. Localize o executável.", error: true);
            path = await BrowseExecutable(app);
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
        TryOtherButton.IsVisible = next != null;
        Grid.SetColumnSpan(WorkedButton, next != null ? 1 : 3);
        TryOtherText.Text = $"Não, tentar {next}";
        AttemptSub.Text = attempt.App == RemoteApp.RDP
            ? "Entre com usuário e senha na janela de conexão. Conectou?"
            : "A janela da sessão abre no próprio aplicativo. Conectou?";

        AttemptBanner.IsVisible = true;
        ShortcutsText.IsVisible = false;
        IntroText.IsVisible = false;
    }

    private void HideAttemptBanner()
    {
        AttemptBanner.IsVisible = false;
        ShortcutsText.IsVisible = true;
        IntroText.IsVisible = true;
    }

    private void DismissBanner_Click(object? sender, RoutedEventArgs e) => HideAttemptBanner();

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

    private void Worked_Click(object? sender, RoutedEventArgs e)
    {
        if (_lastAttempt == null) return;
        if (Find(_lastAttempt.Id) is { } entry)
        {
            entry.Use(_lastAttempt.App, _lastAttempt.Id);
            entry.Confirmed = true;
            if (_lastAttempt.Password is { Length: > 0 } pw && _lastAttempt.App != RemoteApp.RDP &&
                entry.PasswordFor(_lastAttempt.App) != pw)
                entry.SetPassword(_lastAttempt.App, pw);
            SaveHistory();
        }
        HideAttemptBanner();
        ShowToast($"Anotado: {IdFormat.Pretty(_lastAttempt.Id)} usa {_lastAttempt.App}.", icon: "IconCheck");
        UpdateRecommendation();
    }

    private void TryOther_Click(object? sender, RoutedEventArgs e)
    {
        if (_lastAttempt == null || AppOf(TryOtherButton) is not { } next) return;
        var id = Find(_lastAttempt.Id)?.IdFor(next) ?? _lastAttempt.Id;
        Connect(_lastAttempt with { App = next, Id = id });
    }

    // ───────────────────────── Formulário ─────────────────────────

    private void IdBox_TextChanged(object? sender, TextChangedEventArgs e)
    {
        // Digitou outro ID: o nome e a senha eram do acesso anterior.
        var id = IdFormat.Normalize(IdBox.Text ?? "");
        if (!_fillingForm && _formId != null && !id.Equals(_formId, StringComparison.OrdinalIgnoreCase))
        {
            _formId = null;
            NameBox.Text = "";
            _autoName = null;
            PasswordBox.Text = "";
        }
        UpdateRecommendation();
        if (!string.IsNullOrEmpty(IdBox.Text)) ClipChip.IsVisible = false;
    }

    private void UpdateRecommendation()
    {
        var id = IdFormat.Normalize(IdBox.Text ?? "");
        var entry = id.Length > 0 ? Find(id) : null;
        var name = NameBox.Text ?? "";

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
            if (string.IsNullOrWhiteSpace(name) || name == _autoName)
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
            HintDot.Fill = Res("AccentBrush");
            HintText.Text = $"ID novo. Tente o {_recommended}; se não conectar, tente o próximo.";
        }
        else
        {
            _recommended = MostUsedApp();
            HintDot.Fill = Res("TextFaintBrush");
            HintText.Text = "Digite ou cole o ID (ou IP, para RDP).";
        }

        if (entry == null && _autoName != null && NameBox.Text == _autoName)
        {
            NameBox.Text = "";
            _autoName = null;
        }

        bool show = id.Length > 0;
        AnyRec.IsVisible = show && _recommended == RemoteApp.AnyDesk;
        RustRec.IsVisible = show && _recommended == RemoteApp.RustDesk;
        TvRec.IsVisible = show && _recommended == RemoteApp.TeamViewer;
        RdpRec.IsVisible = show && _recommended == RemoteApp.RDP;
    }

    private RemoteApp MostUsedApp()
    {
        var pool = _history.Where(h => h.Confirmed && h.App != RemoteApp.RDP).ToList();
        if (pool.Count == 0) pool = _history.Where(h => h.App != RemoteApp.RDP).ToList();
        var ranked = RemoteApps.ById.Where(IsAvailable).OrderByDescending(a => pool.Count(h => h.App == a)).ToList();
        return ranked.Count > 0 ? ranked[0] : RemoteApp.AnyDesk;
    }

    private void Field_KeyDown(object? sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter)
        {
            e.Handled = true;
            ConnectFromForm(_recommended);
        }
    }

    private void Window_KeyDown(object? sender, KeyEventArgs e)
    {
        if (e.KeyModifiers == KeyModifiers.Alt && e.Key is Key.Left or Key.Right)
        {
            e.Handled = true;
            GoTo(e.Key == Key.Left ? _nav.Back() : _nav.Forward());
            return;
        }
        switch (e.Key)
        {
            case Key.F2: e.Handled = true; ConnectFromForm(RemoteApp.AnyDesk); break;
            case Key.F3: e.Handled = true; ConnectFromForm(RemoteApp.RustDesk); break;
            case Key.F4: e.Handled = true; ConnectFromForm(RemoteApp.TeamViewer); break;
            case Key.F5: e.Handled = true; ConnectFromForm(RemoteApp.RDP); break;
            case Key.Escape when AttemptBanner.IsVisible: e.Handled = true; HideAttemptBanner(); break;
        }
    }

    private void NameBox_LostFocus(object? sender, RoutedEventArgs e)
    {
        var entry = Find(IdFormat.Normalize(IdBox.Text ?? ""));
        var name = (NameBox.Text ?? "").Trim();
        if (entry != null && name.Length > 0 && name != entry.Name)
        {
            entry.Name = name;
            SaveHistory();
            UpdateRecommendation();
        }
    }

    private async void Paste_Click(object? sender, RoutedEventArgs e)
    {
        var text = await GetClipboard();
        if (string.IsNullOrWhiteSpace(text))
        {
            ShowToast("A área de transferência está vazia.", error: true);
            return;
        }
        FillForm(IdFormat.Normalize(text), keepName: false);
    }

    private async void CheckClipboard()
    {
        if (!string.IsNullOrEmpty(IdBox.Text)) { ClipChip.IsVisible = false; return; }
        var text = await GetClipboard();
        if (!IdFormat.LooksLikeId(text)) { ClipChip.IsVisible = false; return; }

        var id = IdFormat.Normalize(text!);
        if (id == _dismissedClip) return;
        ClipChipText.Text = $"Usar ID copiado: {IdFormat.Pretty(id)}";
        ClipChip.Tag = id;
        ClipChip.IsVisible = true;
    }

    private void ClipChip_Click(object? sender, RoutedEventArgs e)
    {
        if (ClipChip.Tag is string id)
        {
            _dismissedClip = id;
            FillForm(id, keepName: false);
        }
    }

    private async Task<string?> GetClipboard()
    {
        try { return Clipboard is { } c ? await Avalonia.Input.Platform.ClipboardExtensions.TryGetTextAsync(c) : null; }
        catch { return null; }
    }

    private async Task SetClipboard(string text)
    {
        try { if (Clipboard is { } c) await c.SetTextAsync(text); }
        catch { }
    }

    private void NameOrPassword_TextChanged(object? sender, TextChangedEventArgs e) => MarkFormId();

    /// <summary>Nome ou senha preenchidos: passam a valer para o ID que está no campo.</summary>
    private void MarkFormId()
    {
        if (_fillingForm || IdBox == null || NameBox == null || PasswordBox == null) return;
        var id = IdFormat.Normalize(IdBox.Text ?? "");
        bool filled = (NameBox.Text ?? "").Trim().Length > 0 || (PasswordBox.Text ?? "").Length > 0;
        _formId = filled && id.Length > 0 ? id : null;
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
        PasswordBox.Text = "";
        IdBox.Text = IdFormat.Pretty(id);
        IdBox.CaretIndex = IdBox.Text.Length;
        IdBox.Focus();
    }

    // ───────────────────────── Histórico ─────────────────────────

    private string Search => (SearchBox.Text ?? "").Trim();

    private HistoryEntry? Find(string id) =>
        _history.FirstOrDefault(h => h.RemoteId.Equals(id, StringComparison.OrdinalIgnoreCase))
        ?? _history.FirstOrDefault(h => h.HasId(id));

    private bool FilterHistory(HistoryEntry h)
    {
        var q = Search;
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

    private IEnumerable<HistoryEntry> Sorted(IEnumerable<HistoryEntry> items) => _settings.SortMode switch
    {
        "nome" => items.OrderBy(h => h.DisplayName, StringComparer.CurrentCultureIgnoreCase),
        "app" => items.OrderBy(h => h.App).ThenBy(h => h.DisplayName, StringComparer.CurrentCultureIgnoreCase),
        "acessos" => items.OrderByDescending(h => h.Count).ThenByDescending(h => h.LastAccess)
                          .ThenBy(h => h.DisplayName, StringComparer.CurrentCultureIgnoreCase),
        _ => items.OrderByDescending(h => h.LastAccess).ThenBy(h => h.DisplayName, StringComparer.CurrentCultureIgnoreCase),
    };

    private void SearchBox_TextChanged(object? sender, TextChangedEventArgs e) => RefreshHistoryView();

    private void RefreshHistoryView()
    {
        if (_history == null) return;
        _visible.Clear();
        foreach (var h in Sorted(_history.Where(FilterHistory))) _visible.Add(h);
        UpdateHistoryHeader();
    }

    private void UpdateHistoryHeader()
    {
        bool searching = Search.Length > 0;
        _nav.Observe(new TabView(_overview, _overview ? null : _activeGroup, _overview ? null : _activeBranch));
        UpdateNavButtons();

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
            HistoryCount.Text = _visible.Count == 0
                ? "Nada encontrado em nenhuma aba"
                : $"{_visible.Count} {(_visible.Count == 1 ? "encontrado" : "encontrados")} em todas as abas";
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
            HistoryCount.Text = _visible.Count == 0
                ? (_activeBranch != null ? "Nenhuma máquina nesta filial" : "Nenhuma máquina nesta aba")
                : Summary(_visible, "máquina", "máquinas");
        }
        else
        {
            HistoryTitle.Text = "Histórico de conexões";
            HistoryCount.Text = _history.Count == 0 ? "Nenhum cliente salvo" : Summary(_history, "acesso", "acessos");
        }
        TabMenuButton.IsVisible = _activeGroup != null && !searching;
        TitleAvatar.IsVisible = _activeGroup != null && !searching && !_overview;
        HistoryList.Classes.Set("ingroup", _activeGroup != null && !searching);
        HistoryList.Classes.Set("inbranch", _activeGroup != null && _activeBranch != null && !searching);

        bool overview = _overview && !searching;
        HistoryScroll.IsVisible = !overview;
        ClientsView.IsVisible = overview;
        ViewButton.IsVisible = SortButton.IsVisible = !overview;
        if (overview) BuildClients();
        BuildBranchBar(show: _activeGroup != null && !searching && !_overview);

        EmptyState.IsVisible = overview ? _settings.Groups.Count == 0 : _visible.Count == 0;
        (EmptyTitle.Text, EmptyText.Text) = overview
            ? ("Nenhum cliente ainda", "Crie uma aba para cada cliente no + ao lado do título, ou use o Importador.")
            : searching
            ? ("Nada encontrado", "Nenhum acesso de nenhuma aba corresponde à busca.")
            : _activeGroup != null
                ? ("Nenhuma máquina aqui ainda", "Conecte com esta aba aberta, ou use o botão ✎ de um acesso para movê-lo para cá.")
                : ("Nenhum acesso ainda", "As conexões feitas aparecem aqui, lembrando qual aplicativo funcionou.");
    }

    // ───────────────────────── Abas ─────────────────────────

    private void RebuildTabs()
    {
        bool searching = Search.Length > 0;
        TabsPanel.Children.Clear();
        TabsPanel.Children.Add(MakeTab(null, "Todas as abas", _settings.Groups.Count, !searching && _overview, overview: true));
        TabsPanel.Children.Add(MakeTab(null, "Histórico de conexões", _history.Count, !searching && !_overview && _activeGroup == null));
        foreach (var g in _settings.Groups)
        {
            int n = _history.Count(h => string.Equals(h.Group, g, StringComparison.OrdinalIgnoreCase));
            TabsPanel.Children.Add(MakeTab(g, g, n, !searching && !_overview && string.Equals(_activeGroup, g, StringComparison.OrdinalIgnoreCase)));
        }
    }

    // ───────────────────────── Todas as abas ─────────────────────────

    /// <summary>Aba "Todas as abas": lista dos clientes em vez das máquinas.</summary>
    private bool _overview;

    /// <summary>Voltar / avançar entre as abas visitadas.</summary>
    private readonly TabNavigation _nav = new();

    private void UpdateNavButtons()
    {
        _nav.Prune(v => v.Group == null || _settings.Groups.Contains(v.Group, StringComparer.OrdinalIgnoreCase));
        NavBackButton.IsEnabled = _nav.CanGoBack;
        NavForwardButton.IsEnabled = _nav.CanGoForward;
    }

    // ───────────────────────── Filiais (subabas) ─────────────────────────

    /// <summary>Chips das filiais da aba aberta: Todas · Matriz · Cecília … · + Filial.</summary>
    private void BuildBranchBar(bool show)
    {
        BranchBar.Children.Clear();
        BranchBar.IsVisible = show;
        if (!show || _activeGroup is not { } group) return;

        var inGroup = _history.Where(h => string.Equals(h.Group, group, StringComparison.OrdinalIgnoreCase)).ToList();
        var branches = BranchList.Get(_settings, group);
        if (_activeBranch != null && !branches.Contains(_activeBranch, StringComparer.OrdinalIgnoreCase)) _activeBranch = null;

        Button Chip(string text, int? count, bool active, string? help)
        {
            var content = new StackPanel { Orientation = Avalonia.Layout.Orientation.Horizontal, Spacing = 7 };
            content.Children.Add(new TextBlock { Text = text });
            if (count != null)
                content.Children.Add(new TextBlock { Text = count.Value.ToString(), Opacity = active ? 0.9 : 0.5 });
            var chip = new Button { Classes = { "f", "chip" }, Content = content, Margin = new Thickness(0, 0, 6, 6) };
            chip.Classes.Set("active", active);
            if (help != null) ToolTip.SetTip(chip, help);
            Avalonia.Automation.AutomationProperties.SetName(chip, text);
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
                Text = $"{loose} sem filial", FontSize = 12, Margin = new Thickness(4, 7, 10, 0),
                Foreground = (IBrush)this.FindResource("TextFaintBrush")!,
            });

        var add = Chip(branches.Count == 0 ? "+ Criar filial" : "+ Filial", null, false, "Divida a aba em filiais, lojas ou unidades");
        add.Foreground = (IBrush)this.FindResource("AccentBrush")!;
        add.Click += async (_, _) => await NewBranch(group);
    }

    private void SetBranch(string? branch)
    {
        _activeBranch = branch;
        RefreshHistoryView();
    }

    private async Task NewBranch(string group)
    {
        var name = await TextPrompt.Ask(this, "Nova filial",
            $"Crie uma filial dentro de {group} (ex.: Matriz, Loja 2, Centro). Conectar com ela aberta já salva a máquina nela.",
            "Criar filial", watermark: "Nome da filial");
        if (name == null) return;
        var branch = BranchList.Ensure(_settings, group, name);
        TrySaveSettings();
        SetBranch(branch);
    }

    private void BranchMenu(Control target, string group, string branch) => ShowMenu(target, branch, new[]
    {
        new MenuEntry("Renomear filial", async () => await RenameBranch(group, branch), IconKey: "IconEdit"),
        new MenuEntry("Excluir filial", () => DeleteBranch(group, branch), IconKey: "IconDelete", Danger: true,
                      Hint: "As máquinas continuam na aba"),
    });

    private async Task RenameBranch(string group, string branch)
    {
        var name = await TextPrompt.Ask(this, "Renomear filial", $"Novo nome para a filial {branch} de {group}.", "Salvar", branch);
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
        ShowToast($"Filial \"{branch}\" excluída. As máquinas continuam em {group}.", icon: "IconDelete",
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

    private void NavBack_Click(object? sender, RoutedEventArgs e) => GoTo(_nav.Back());
    private void NavForward_Click(object? sender, RoutedEventArgs e) => GoTo(_nav.Forward());

    private void GoTo(TabView? view)
    {
        if (view is not { } v) return;
        TabsPopup.IsOpen = false;
        _overview = v.Overview;
        _activeGroup = v.Group;
        _activeBranch = v.Group != null ? v.Branch : null;
        if (Search.Length > 0) SearchBox.Text = "";
        else RefreshHistoryView();
    }

    private void Window_PointerReleased(object? sender, PointerReleasedEventArgs e)
    {
        // Botões laterais do mouse (voltar / avançar).
        if (e.InitialPressMouseButton == MouseButton.XButton1) { e.Handled = true; GoTo(_nav.Back()); }
        else if (e.InitialPressMouseButton == MouseButton.XButton2) { e.Handled = true; GoTo(_nav.Forward()); }
    }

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
            var gName = new TextBlock { Text = g, FontSize = 14.5, FontWeight = FontWeight.SemiBold, TextTrimming = TextTrimming.CharacterEllipsis };
            ToolTip.SetTip(gName, g);
            text.Children.Add(gName);
            text.Children.Add(new TextBlock
            {
                Text = detail, FontSize = 12, Margin = new Thickness(0, 2, 0, 0), TextTrimming = TextTrimming.CharacterEllipsis,
                Foreground = Res("TextDimBrush"),
            });

            var logos = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center, Spacing = 4 };
            foreach (var app in RemoteApps.All.Where(a => items.Any(h => h.Ids.ContainsKey(a))))
            {
                var logo = new AppLogo { App = app, Width = 20, Height = 20, CornerRadius = new CornerRadius(5) };
                ToolTip.SetTip(logo, $"{items.Count(h => h.Ids.ContainsKey(app))} com {app}");
                logos.Children.Add(logo);
            }

            var chevron = new Path
            {
                Data = Geo("IconChevronDown"), Width = 11, Height = 11, Stretch = Stretch.Uniform, Fill = Res("TextFaintBrush"),
                Margin = new Thickness(14, 0, 2, 0), VerticalAlignment = VerticalAlignment.Center,
                RenderTransform = new RotateTransform(-90),
            };

            var grid = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,*,Auto,Auto") };
            Grid.SetColumn(text, 1); Grid.SetColumn(logos, 2); Grid.SetColumn(chevron, 3);
            grid.Children.Add(avatar); grid.Children.Add(text); grid.Children.Add(logos); grid.Children.Add(chevron);

            var row = new Button { Classes = { "f", "client" }, Content = grid };
            ToolTip.SetTip(row, $"Abrir {g}");
            var group = g;
            row.Click += (_, _) => OpenGroup(group);
            ClientsPanel.Children.Add(row);
        }

        if (_settings.Groups.Count == 0) return;
        var add = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(10, 2, 0, 2), Spacing = 12 };
        add.Children.Add(new Path { Data = Geo("IconAdd"), Width = 13, Height = 13, Stretch = Stretch.Uniform, Fill = Res("AccentBrush"),
                                    VerticalAlignment = VerticalAlignment.Center });
        add.Children.Add(new TextBlock { Text = "Novo cliente", FontWeight = FontWeight.SemiBold, Foreground = Res("AccentBrush") });
        var addButton = new Button { Classes = { "f", "client" }, Content = add };
        addButton.Click += (_, _) => OpenTabPopup(addButton, rename: false);
        ClientsPanel.Children.Add(addButton);
    }

    // ───────────────────────── Logo das abas ─────────────────────────

    private Border GroupAvatar(string group, double size)
    {
        var look = GroupLooks.Get(_settings, group);
        return BuildAvatar(group, look, size, GroupLooks.ImagePath(look));
    }

    /// <summary>Quadrado arredondado com a imagem da aba, ou as letras na cor da aba.</summary>
    private static Border BuildAvatar(string group, GroupLook? look, double size, string? imageFile)
    {
        var color = Color.Parse(GroupLooks.ColorFor(group, look));
        var radius = new CornerRadius(size * 0.28);
        var box = new Border
        {
            Width = size, Height = size, CornerRadius = radius, VerticalAlignment = VerticalAlignment.Center,
            BorderThickness = new Thickness(1), ClipToBounds = true,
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
                Text = GroupLooks.SymbolFor(group, look), FontSize = Math.Round(size * 0.37, 1), FontWeight = FontWeight.SemiBold,
                Foreground = new SolidColorBrush(color),
                HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center,
            };
        }
        return box;
    }

    private static Avalonia.Media.Imaging.Bitmap? LoadImage(string path)
    {
        try { return new Avalonia.Media.Imaging.Bitmap(path); }
        catch { return null; }
    }

    /// <summary>Copia a imagem escolhida para a pasta de dados, reduzida para 160 px.</summary>
    private static string SaveLogo(string source)
    {
        using var full = new Avalonia.Media.Imaging.Bitmap(source);
        double scale = Math.Min(1, 160.0 / Math.Max(full.PixelSize.Width, full.PixelSize.Height));
        var size = new PixelSize(Math.Max(1, (int)Math.Round(full.PixelSize.Width * scale)),
                                 Math.Max(1, (int)Math.Round(full.PixelSize.Height * scale)));
        using var small = full.CreateScaledBitmap(size);
        Directory.CreateDirectory(GroupLooks.LogoFolder);
        var name = GroupLooks.NewImageName();
        small.Save(System.IO.Path.Combine(GroupLooks.LogoFolder, name));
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
        var name = (TabNameBox.Text ?? "").Trim();
        if (name.Length == 0) name = "?";
        LookPreview.Content = BuildAvatar(name, _editLook, 64, EditImageFile);
        bool hasImage = EditImageFile != null;
        LookImageText.Text = hasImage ? "Trocar imagem" : "Escolher imagem";
        LookRemoveImageButton.IsVisible = hasImage;
        LookSymbolBox.Watermark = $"Letras (ex.: {GroupLooks.Initials(name)})";
        LookSymbolBox.IsEnabled = !hasImage;
        LookSymbolBox.Opacity = hasImage ? 0.45 : 1;

        LookColors.Children.Clear();
        LookColors.Children.Add(ColorSwatch(null, GroupLooks.AutoColor(name), string.IsNullOrEmpty(_editLook.Color)));
        foreach (var hex in GroupLooks.Palette)
            LookColors.Children.Add(ColorSwatch(hex, hex, string.Equals(_editLook.Color, hex, StringComparison.OrdinalIgnoreCase)));
    }

    private Control ColorSwatch(string? value, string show, bool selected)
    {
        var c = Color.Parse(show);
        var dot = new Border
        {
            Width = 20, Height = 20, CornerRadius = new CornerRadius(10),
            Background = new SolidColorBrush(value == null ? Color.FromArgb(0x33, c.R, c.G, c.B) : c),
            BorderBrush = new SolidColorBrush(c), BorderThickness = new Thickness(value == null ? 1.5 : 0),
            HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center,
        };
        if (value == null)
            dot.Child = new TextBlock
            {
                Text = "A", FontSize = 11, FontWeight = FontWeight.Bold, Foreground = new SolidColorBrush(c),
                HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center,
            };
        var ring = new Border
        {
            Width = 28, Height = 28, CornerRadius = new CornerRadius(14), Child = dot, Margin = new Thickness(0, 0, 3, 3),
            BorderThickness = new Thickness(2), Background = Brushes.Transparent, Cursor = new Cursor(StandardCursorType.Hand),
            BorderBrush = selected ? Res("TextBrush") : Brushes.Transparent,
        };
        ToolTip.SetTip(ring, value == null ? "Cor automática (pelo nome)" : "Usar esta cor");
        ring.Tapped += (_, _) => { _editLook.Color = value; UpdateLookEditor(); };
        return ring;
    }

    private void TabName_Changed(object? sender, TextChangedEventArgs e)
    {
        if (TabPopup.IsOpen && !_loadingLook) UpdateLookEditor();
    }

    private void LookSymbol_Changed(object? sender, TextChangedEventArgs e)
    {
        if (_loadingLook) return;
        _editLook.Symbol = GroupLooks.ClampSymbol(LookSymbolBox.Text ?? "");
        UpdateLookEditor();
    }

    private async void LookImage_Click(object? sender, RoutedEventArgs e)
    {
        TabPopup.IsLightDismissEnabled = false; // o balão não fecha enquanto a janela de arquivos está aberta
        try
        {
            var files = await StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
            {
                Title = "Escolher a logo da aba", AllowMultiple = false,
                FileTypeFilter = new[] { new FilePickerFileType("Imagens") { Patterns = new[] { "*.png", "*.jpg", "*.jpeg", "*.bmp", "*.gif" } } },
            });
            if (files.Count == 0 || files[0].TryGetLocalPath() is not { } path) return;
            if (LoadImage(path) == null) { ShowToast("Não foi possível abrir essa imagem.", error: true); return; }
            _pendingImage = path;
            UpdateLookEditor();
        }
        finally { TabPopup.IsLightDismissEnabled = true; }
    }

    private void LookRemoveImage_Click(object? sender, RoutedEventArgs e)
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

    private void OpenGroup(string? group)
    {
        _overview = false;
        _activeGroup = group;
        _activeBranch = null;
        if (Search.Length > 0) SearchBox.Text = "";
        else RefreshHistoryView();
    }

    private Button MakeTab(string? group, string label, int count, bool active, bool overview = false)
    {
        var row = new Grid { ColumnDefinitions = new ColumnDefinitions("22,*,Auto") };
        row.Children.Add(group != null && !overview
            ? GroupAvatar(group, 22)
            : new Path
            {
                Data = Geo(overview ? "IconGrid" : "IconHistory"), Width = 14, Height = 14, Stretch = Stretch.Uniform,
                Fill = Res(active ? "AccentBrush" : "TextDimBrush"), HorizontalAlignment = HorizontalAlignment.Left,
                VerticalAlignment = VerticalAlignment.Center,
            });
        var text = new TextBlock
        {
            Text = label, Margin = new Thickness(8, 0, 10, 0), TextTrimming = TextTrimming.CharacterEllipsis,
            FontWeight = active ? FontWeight.SemiBold : FontWeight.Normal, VerticalAlignment = VerticalAlignment.Center,
        };
        ToolTip.SetTip(text, label);
        Grid.SetColumn(text, 1);
        row.Children.Add(text);
        Control right = active
            ? new Path { Data = Geo("IconCheck"), Width = 12, Height = 12, Stretch = Stretch.Uniform, Fill = Res("AccentBrush"),
                         VerticalAlignment = VerticalAlignment.Center }
            : new TextBlock { Text = count.ToString(), FontSize = 12.5, Foreground = Res("TextFaintBrush"),
                              VerticalAlignment = VerticalAlignment.Center };
        Grid.SetColumn(right, 2);
        row.Children.Add(right);

        var button = new Button { Classes = { "f", "menu" }, Content = row };
        button.Click += (_, _) =>
        {
            TabsPopup.IsOpen = false;
            _overview = overview;
            _activeGroup = group;
            _activeBranch = null;
            if (Search.Length > 0) SearchBox.Text = "";
            else RefreshHistoryView();
        };
        return button;
    }

    private void TabSwitch_Click(object? sender, RoutedEventArgs e)
    {
        RebuildTabs();
        TabsPopup.PlacementTarget = TabSwitchButton;
        TabsPopup.HorizontalOffset = -12;
        TabsPopup.IsOpen = true;
    }

    private void TabsPopup_Opened(object? sender, EventArgs e) => TabChevron.Data = Geo("IconChevronUp");
    private void TabsPopup_Closed(object? sender, EventArgs e) => TabChevron.Data = Geo("IconChevronDown");

    private void NewTab_Click(object? sender, RoutedEventArgs e) => OpenTabPopup(NewTabButton, rename: false);

    private void NewTabFromList_Click(object? sender, RoutedEventArgs e)
    {
        TabsPopup.IsOpen = false;
        OpenTabPopup(TabSwitchButton, rename: false);
    }

    private void TabMenu_Click(object? sender, RoutedEventArgs e) => OpenTabPopup(TabMenuButton, rename: true);

    private string EnsureGroup(string name)
    {
        name = name.Trim();
        var existing = _settings.Groups.FirstOrDefault(g => g.Equals(name, StringComparison.OrdinalIgnoreCase));
        if (existing != null) return existing;
        _settings.Groups.Add(name);
        TrySaveSettings();
        return name;
    }

    private void OpenTabPopup(Control target, bool rename)
    {
        _tabRename = rename;
        TabPopupTitle.Text = rename ? "Editar aba" : "Nova aba";
        TabPopupHint.Text = rename
            ? "Mude o nome, a logo e a cor. Ao excluir, as máquinas continuam no Histórico."
            : "Agrupe as máquinas de um cliente, como \"Padaria\".";
        _loadingLook = true;
        TabNameBox.Text = rename ? _activeGroup ?? "" : "";
        LoadLookEditor(rename ? _activeGroup : null);
        TabDeleteButton.IsVisible = rename;
        TabPopup.PlacementTarget = target;
        TabPopup.HorizontalOffset = -12;
        TabPopup.IsOpen = true;
    }

    private void TabPopup_Opened(object? sender, EventArgs e)
    {
        TabNameBox.Focus();
        TabNameBox.SelectAll();
    }

    private void TabPopup_KeyDown(object? sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter) { e.Handled = true; SaveTab(); }
        else if (e.Key == Key.Escape) { e.Handled = true; TabPopup.IsOpen = false; }
    }

    private void TabSave_Click(object? sender, RoutedEventArgs e) => SaveTab();

    private void SaveTab()
    {
        var name = (TabNameBox.Text ?? "").Trim();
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
        if (Search.Length > 0) SearchBox.Text = "";
        else RefreshHistoryView();
    }

    private void TabDelete_Click(object? sender, RoutedEventArgs e)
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

        ShowToast($"Aba \"{group}\" excluída. As máquinas continuam no Histórico.", icon: "IconDelete",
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

    // ───────────────────────── Menus: exibição, ordem, lista ─────────────────────────

    private sealed record MenuEntry(string Text, Action? Action, bool Checked = false, string? IconKey = null,
                                    IBrush? Color = null, bool Danger = false, string? Hint = null, IImage? Logo = null)
    {
        public static readonly MenuEntry Separator = new("-", null);
    }

    private void ShowMenu(Control target, string title, IEnumerable<MenuEntry> items)
    {
        MenuTitle.Text = title.ToUpperInvariant();
        MenuPanel.Children.Clear();
        foreach (var item in items)
        {
            if (item == MenuEntry.Separator)
            {
                MenuPanel.Children.Add(new Border { Height = 1, Margin = new Thickness(6, 4), Background = Res("LineBrush") });
                continue;
            }

            var color = item.Danger ? Res("DangerBrush") : item.Color ?? Res(item.Checked ? "AccentBrush" : "TextDimBrush");
            var row = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,*,Auto") };
            if (item.Logo != null || item.IconKey != null)
            {
                Control icon = item.IconKey is { } key && key.StartsWith("Icon")
                    ? new Border
                    {
                        Width = 30, Height = 30, CornerRadius = new CornerRadius(8),
                        Background = item.Color != null ? Brushes.Transparent : new SolidColorBrush(Color.Parse("#1F7C8CFF")),
                        Child = new Path { Data = Geo(key), Width = 15, Height = 15, Stretch = Stretch.Uniform, Fill = color },
                    }
                    : new Border { Width = 30, Height = 30 };
                if (item.Logo != null)
                    icon = new AppLogo { App = Enum.Parse<RemoteApp>(item.IconKey!), Width = 24, Height = 24,
                                         CornerRadius = new CornerRadius(6), Margin = new Thickness(3) };
                row.Children.Add(icon);
            }
            var label = new StackPanel { Margin = new Thickness(10, 0, 8, 0), VerticalAlignment = VerticalAlignment.Center };
            label.Children.Add(new TextBlock
            {
                Text = item.Text, TextTrimming = TextTrimming.CharacterEllipsis,
                FontWeight = item.Checked ? FontWeight.SemiBold : FontWeight.Normal,
                Foreground = item.Danger ? color : Res("TextBrush"),
            });
            if (item.Hint != null)
                label.Children.Add(new TextBlock { Text = item.Hint, FontSize = 11.5, Foreground = Res("TextDimBrush") });
            Grid.SetColumn(label, 1);
            row.Children.Add(label);
            if (item.Checked)
            {
                var check = new Path { Data = Geo("IconCheck"), Width = 13, Height = 13, Stretch = Stretch.Uniform,
                                       Fill = Res("AccentBrush"), VerticalAlignment = VerticalAlignment.Center };
                Grid.SetColumn(check, 2);
                row.Children.Add(check);
            }

            var button = new Button { Classes = { "f", "menu" }, Content = row, Padding = new Thickness(8, 6) };
            var action = item.Action;
            button.Click += (_, _) => { MenuPopup.IsOpen = false; action?.Invoke(); };
            MenuPanel.Children.Add(button);
        }

        MenuPopup.PlacementTarget = target;
        MenuPopup.HorizontalOffset = 12;
        MenuPopup.IsOpen = true;
    }

    private void ViewMenu_Click(object? sender, RoutedEventArgs e) => ShowMenu(ViewButton, "Exibição", new[]
    {
        new MenuEntry("Lista", () => SetViewMode("lista"), _settings.ViewMode == "lista", "IconList", Hint: "Detalhes e atalhos de cada app"),
        new MenuEntry("Blocos grandes", () => SetViewMode("grandes"), _settings.ViewMode == "grandes", "IconGrid", Hint: "Cartões com a cor do aplicativo"),
        new MenuEntry("Blocos pequenos", () => SetViewMode("pequenos"), _settings.ViewMode == "pequenos", "IconModule", Hint: "Mais máquinas na tela"),
    });

    private void SortMenu_Click(object? sender, RoutedEventArgs e) => ShowMenu(SortButton, "Ordenar por", new[]
    {
        new MenuEntry("Mais recentes", () => SetSort("recentes"), _settings.SortMode == "recentes"),
        new MenuEntry("Nome (A–Z)", () => SetSort("nome"), _settings.SortMode == "nome"),
        new MenuEntry("Aplicativo", () => SetSort("app"), _settings.SortMode == "app"),
        new MenuEntry("Mais acessados", () => SetSort("acessos"), _settings.SortMode == "acessos"),
    });

    private void ListMenu_Click(object? sender, RoutedEventArgs e) => ShowMenu(ListMenuButton, "Lista de acessos", new[]
    {
        new MenuEntry("Importar do AnyDesk e RustDesk", ImportFromApps, IconKey: "IconMonitor",
                      Color: new SolidColorBrush(Color.Parse("#C9A0FF")), Hint: "Traz as máquinas já acessadas neste PC"),
        new MenuEntry("Importar lista", ImportList, IconKey: "IconPlaylistAdd", Hint: "Pacote .elo ou planilha .csv"),
        new MenuEntry("Baixar modelo de planilha", DownloadTemplate, IconKey: "IconDownload", Color: Res("SuccessBrush"),
                      Hint: "aba ; nome ; anydesk ; rustdesk …"),
        new MenuEntry("Exportar lista", ExportList, IconKey: "IconUpload", Color: new SolidColorBrush(Color.Parse("#F5B85C")),
                      Hint: "Com as logos das abas, para enviar a um colega"),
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
        RefreshHistoryView();
    }

    private void ApplyViewMode()
    {
        var (template, wrap, icon) = _settings.ViewMode switch
        {
            "grandes" => ("HistoryTileLarge", true, "IconGrid"),
            "pequenos" => ("HistoryTileSmall", true, "IconModule"),
            _ => ("HistoryItem", false, "IconList"),
        };
        HistoryList.ItemTemplate = (IDataTemplate)Resources[template]!;
        HistoryList.ItemsPanel = wrap
            ? new FuncTemplate<Panel?>(() => new WrapPanel())
            : new FuncTemplate<Panel?>(() => new StackPanel());
        ViewIcon.Data = Geo(icon);
    }

    // ───────────────────────── Importar / exportar ─────────────────────────

    private static readonly FilePickerFileType CsvType = new("Planilha CSV") { Patterns = new[] { "*.csv", "*.txt" } };

    private async void DownloadTemplate()
    {
        var file = await StorageProvider.SaveFilePickerAsync(new FilePickerSaveOptions
        {
            Title = "Salvar modelo de planilha", SuggestedFileName = "modelo-elo.csv", DefaultExtension = "csv",
            FileTypeChoices = new[] { CsvType },
        });
        if (file?.TryGetLocalPath() is { } path)
            SaveCsv(path, CsvList.Template(), "Modelo salvo. Preencha e use \"Importar lista\".");
    }

    private static readonly FilePickerFileType EloType = new("Pacote do Elo, com logos das abas") { Patterns = new[] { "*.elo" } };

    private void ExportList()
    {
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
        string.Concat(name.Select(c => System.IO.Path.GetInvalidFileNameChars().Contains(c) || c == '/' ? '-' : c)).Trim();

    private async void ExportEntries(List<HistoryEntry> entries, string[]? groups, string fileName)
    {
        var file = await StorageProvider.SaveFilePickerAsync(new FilePickerSaveOptions
        {
            Title = "Exportar acessos", SuggestedFileName = fileName + EloPackage.Extension, DefaultExtension = "elo",
            FileTypeChoices = new[] { EloType, CsvType },
        });
        if (file?.TryGetLocalPath() is not { } path) return;

        var message = $"{entries.Count} {(entries.Count == 1 ? "acesso exportado" : "acessos exportados")}.";
        string? packagePassword = null;
        int passwords = EloPackage.CountPasswords(entries);
        if (EloPackage.IsPackage(path) && passwords > 0)
        {
            packagePassword = await PasswordPrompt.Ask(this, "Incluir as senhas?",
                $"{passwords} {(passwords == 1 ? "senha salva pode" : "senhas salvas podem")} ir no pacote, protegidas por uma senha " +
                "que você cria agora. Passe essa senha ao colega por outro meio (ligação, pessoalmente), não junto do arquivo.",
                confirm: true, okText: "Incluir senhas", skipText: "Exportar sem senhas");
            if (packagePassword == null) return; // cancelou: não exporta
            if (packagePassword.Length == 0) packagePassword = null;
            else message = message.TrimEnd('.') + $", com {passwords} {(passwords == 1 ? "senha" : "senhas")}.";
        }
        else if (!EloPackage.IsPackage(path) && passwords > 0)
            message += " As senhas não vão no CSV.";

        try
        {
            if (EloPackage.IsPackage(path)) EloPackage.Save(path, entries, _settings, groups, packagePassword);
            else CsvList.Save(path, CsvList.Export(entries));
            ShowToast(message, icon: "IconCheck", actionText: "Abrir pasta", action: () =>
            {
                try { RemoteLauncher.Open(System.IO.Path.GetDirectoryName(path)!); }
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
            ShowToast(message, icon: "IconCheck", actionText: "Abrir", action: () =>
            {
                try { RemoteLauncher.Open(file); }
                catch (Exception ex) { ShowToast($"Não foi possível abrir: {ex.Message}", error: true); }
            });
        }
        catch (Exception ex)
        {
            ShowToast($"Não foi possível salvar: {ex.Message}", error: true);
        }
    }

    private async void ImportFromApps()
    {
        var window = new ImporterWindow(new HostImportTarget(this), standalone: false);
        await window.ShowDialog(this);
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
            w.RebuildTabs();
            w.RefreshHistoryView();
            if (summary.Added > 0)
                w.ShowToast($"{summary.Added} {(summary.Added == 1 ? "máquina importada" : "máquinas importadas")}.", icon: "IconCheck");
            return summary;
        }
    }

    private async void ImportList()
    {
        var files = await StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
        {
            Title = "Importar lista de acessos", AllowMultiple = false,
            FileTypeFilter = new[] { new FilePickerFileType("Lista do Elo") { Patterns = new[] { "*.elo", "*.csv", "*.txt" } },
                                     FilePickerFileTypes.All },
        });
        if (files.Count > 0 && files[0].TryGetLocalPath() is { } path) ImportFile(path);
    }

    /// <summary>Importa um pacote .elo (abas com logo) ou uma planilha .csv.</summary>
    public async void ImportFile(string path)
    {
        CsvList.ParseResult result;
        EloPackage.Content? package = null;
        try
        {
            if (EloPackage.IsPackage(path))
            {
                package = EloPackage.Load(path);
                result = CsvList.Parse(package.Csv);
            }
            else result = CsvList.Parse(CsvList.Load(path));
        }
        catch (Exception ex) { ShowToast($"Não foi possível ler o arquivo: {ex.Message}", error: true); return; }

        // Pacote com senhas: pergunta antes de importar. Cancelar não importa nada.
        List<EloPackage.SavedPassword>? passwords = null;
        if (package is { HasPasswords: true })
        {
            var text = "Este pacote tem senhas protegidas. Digite a senha do pacote que quem enviou passou para você.";
            while (true)
            {
                var pw = await PasswordPrompt.Ask(this, "Senha do pacote", text, confirm: false, okText: "Abrir senhas",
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

        if (added + updated > 0 || unlocked > 0)
        {
            SaveHistory();
            RebuildTabs();
            var tabs = result.Rows.Select(r => r.Group).Where(g => g != null).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
            if (tabs.Count == 1) GoTo(new TabView(false, EnsureGroup(tabs[0]!)));
            else RefreshHistoryView();
        }

        var summary = $"{added} {(added == 1 ? "acesso importado" : "acessos importados")}" +
                      (updated > 0 ? $", {updated} atualizado{(updated == 1 ? "" : "s")}" : "") +
                      (unlocked > 0 ? $", {unlocked} {(unlocked == 1 ? "senha" : "senhas")}" : "") +
                      (result.Errors.Count > 0 ? $", {result.Errors.Count} com erro" : "") + ".";
        ShowToast(summary, error: added + updated == 0, icon: added + updated > 0 ? "IconCheck" : null);

        if (result.Errors.Count > 0)
        {
            var shown = result.Errors.Take(15).ToList();
            if (result.Errors.Count > shown.Count) shown.Add($"... e mais {result.Errors.Count - shown.Count}.");
            await MessageWindow.Show(this, "Importar lista",
                "Estas linhas não foram importadas:\n\n" + string.Join("\n", shown) +
                "\n\nColunas: aba;nome;id;aplicativo;anydesk;rustdesk;teamviewer;rdp.\n" +
                "Cada linha precisa de pelo menos um ID.");
        }
    }

    // ───────────────────────── Balão de edição ─────────────────────────

    private void OpenEditPopup(HistoryEntry h, Control target)
    {
        _editing = h;
        _editGroup = h.Group;
        _editBranch = h.Branch;
        EditSubtitle.Text = $"{h.DisplayId}  ·  {h.AppName}";
        EditNameBox.Text = h.Name;
        foreach (var (app, box) in EditIdBoxes) box.Text = h.IdFor(app) is { } id ? IdFormat.Pretty(id) : "";
        foreach (var (app, box) in EditPassBoxes) box.Text = h.PasswordFor(app) ?? "";
        EditNewGroupBox.Text = "";
        BuildEditGroups();
        EditPopup.PlacementTarget = target;
        EditPopup.HorizontalOffset = 12;
        EditPopup.IsOpen = true;
    }

    private void BuildEditGroups()
    {
        EditGroupsPanel.Children.Clear();
        foreach (var g in _settings.Groups.Cast<string?>().Prepend(null))
        {
            var chip = new Button { Classes = { "f", "chip" }, Content = g ?? "Sem aba" };
            chip.Classes.Set("active", string.Equals(g, _editGroup, StringComparison.OrdinalIgnoreCase));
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
        EditBranchSection.IsVisible = _editGroup != null;
        EditBranchesPanel.Children.Clear();
        EditNewBranchBox.Text = "";
        if (_editGroup == null) return;
        foreach (var b in BranchList.Get(_settings, _editGroup).Cast<string?>().Prepend(null))
        {
            var chip = new Button { Classes = { "f", "chip" }, Content = b ?? "Sem filial" };
            chip.Classes.Set("active", string.Equals(b, _editBranch, StringComparison.OrdinalIgnoreCase));
            chip.Click += (_, _) => { _editBranch = b; BuildEditGroups(); };
            EditBranchesPanel.Children.Add(chip);
        }
    }

    private void EditPopup_Opened(object? sender, EventArgs e)
    {
        EditNameBox.Focus();
        EditNameBox.SelectAll();
    }

    private void EditPopup_KeyDown(object? sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter) { e.Handled = true; SaveEdit(); }
        else if (e.Key == Key.Escape) { e.Handled = true; EditPopup.IsOpen = false; }
    }

    private void EditSave_Click(object? sender, RoutedEventArgs e) => SaveEdit();
    private void EditCancel_Click(object? sender, RoutedEventArgs e) => EditPopup.IsOpen = false;

    private (RemoteApp App, TextBox Box)[] EditIdBoxes => new[]
    {
        (RemoteApp.AnyDesk, EditIdAny), (RemoteApp.RustDesk, EditIdRust),
        (RemoteApp.TeamViewer, EditIdTv), (RemoteApp.RDP, EditIdRdp),
    };

    private (RemoteApp App, TextBox Box)[] EditPassBoxes => new[]
    {
        (RemoteApp.AnyDesk, EditPassAny), (RemoteApp.RustDesk, EditPassRust), (RemoteApp.TeamViewer, EditPassTv),
    };

    private void SaveEdit()
    {
        if (_editing is not { } h) return;

        var ids = new Dictionary<RemoteApp, string>();
        foreach (var (app, box) in EditIdBoxes)
        {
            var id = IdFormat.Normalize(box.Text ?? "");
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
            EditIdAny.Focus();
            return;
        }
        if (ids.Count != h.Ids.Count || ids.Any(kv => h.IdFor(kv.Key) != kv.Value))
        {
            h.SetIds(ids);
            h.Confirmed = true;
        }
        foreach (var (app, box) in EditPassBoxes)
        {
            var pw = ids.ContainsKey(app) ? box.Text ?? "" : "";
            if (pw != (h.PasswordFor(app) ?? "")) h.SetPassword(app, pw);
        }

        var newGroup = (EditNewGroupBox.Text ?? "").Trim();
        if (newGroup.Length > 0 && !string.Equals(newGroup, _editGroup, StringComparison.OrdinalIgnoreCase))
        {
            _editGroup = EnsureGroup(newGroup);
            _editBranch = null;
        }
        var newBranch = (EditNewBranchBox.Text ?? "").Trim();
        if (_editGroup != null && newBranch.Length > 0)
        {
            _editBranch = BranchList.Ensure(_settings, _editGroup, newBranch);
            TrySaveSettings();
        }

        h.Name = (EditNameBox.Text ?? "").Trim();
        h.Group = _editGroup;
        h.Branch = _editGroup != null ? _editBranch : null;
        SaveHistory();
        EditPopup.IsOpen = false;
        RefreshHistoryView();
        if (IdFormat.Normalize(IdBox.Text ?? "").Equals(h.RemoteId, StringComparison.OrdinalIgnoreCase))
        {
            NameBox.Text = h.Name;
            _autoName = h.Name;
            UpdateRecommendation();
        }
        ShowToast(h.Group == null ? $"{h.DisplayName} atualizado." : $"{h.DisplayName} salvo em {h.GroupLabel}.", icon: "IconCheck");
    }

    private void SaveHistory()
    {
        try { Storage.SaveHistory(_history); }
        catch (Exception ex) { ShowToast($"Falha ao salvar o histórico: {ex.Message}", error: true); }
        UpdateHistoryHeader();
    }

    // ───────────────────────── Itens do histórico ─────────────────────────

    private static bool IsInsideButton(object? source)
    {
        for (var v = source as Visual; v != null; v = v.GetVisualParent())
        {
            if (v is Button) return true;
            if (v is ContentPresenter { Parent: ItemsControl }) return false;
        }
        return false;
    }

    private void Item_Tapped(object? sender, TappedEventArgs e)
    {
        if (IsInsideButton(e.Source)) return;
        if ((sender as Control)?.DataContext is HistoryEntry h) FillForm(h.RemoteId, keepName: false, name: h.Name);
    }

    private void Item_DoubleTapped(object? sender, TappedEventArgs e)
    {
        if (IsInsideButton(e.Source)) return;
        if ((sender as Control)?.DataContext is HistoryEntry h) Connect(new Attempt(h.RemoteId, h.Name, null, h.App));
    }

    private static HistoryEntry? EntryOf(object? sender) => (sender as Control)?.Tag as HistoryEntry;

    private void RowApp_Click(object? sender, RoutedEventArgs e)
    {
        if (EntryOf(sender) is { } h && AppOf(sender) is { } app) ConnectEntry(h, app);
    }

    private void RowCopy_Click(object? sender, RoutedEventArgs e)
    {
        if (EntryOf(sender) is { } h) CopyEntry(h);
    }

    private void RowEdit_Click(object? sender, RoutedEventArgs e)
    {
        if (EntryOf(sender) is { } h) OpenEditPopup(h, (Control)sender!);
    }

    private void RowDelete_Click(object? sender, RoutedEventArgs e)
    {
        if (EntryOf(sender) is { } h) DeleteEntry(h);
    }

    private void RowMenu_Click(object? sender, RoutedEventArgs e)
    {
        if (EntryOf(sender) is not { } h) return;
        var target = (Control)sender!;
        var items = new List<MenuEntry>();
        var apps = h.IsMulti ? h.Ids.Keys.OrderBy(a => a).ToArray()
                 : h.IsAddress ? new[] { RemoteApp.RDP } : RemoteApps.ById;
        foreach (var app in apps)
            items.Add(new MenuEntry($"Conectar com {app}", () => ConnectEntry(h, app), Checked: h.App == app,
                                    IconKey: app.ToString(), Logo: AppIcons.Get(app) ?? new DrawingImage(),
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
    private void RowSwitchId_Click(object? sender, RoutedEventArgs e)
    {
        if ((sender as Control)?.Tag is not IdLink link) return;
        link.Entry.Select(link.App);
        SaveHistory();
        RefreshHistoryView();
        FillForm(link.Id, keepName: false, name: link.Entry.Name);
    }

    private async void CopyEntry(HistoryEntry h)
    {
        await SetClipboard(h.RemoteId);
        _dismissedClip = h.RemoteId;
        ShowToast($"ID {h.DisplayId} copiado.", icon: "IconCopy");
    }

    private void DeleteEntry(HistoryEntry h)
    {
        _lastRemoved = (h, _history.IndexOf(h));
        _history.Remove(h);
        SaveHistory();
        RefreshHistoryView();
        UpdateRecommendation();
        ShowToast($"{h.DisplayName} removido.", icon: "IconDelete", actionText: "Desfazer", action: () =>
        {
            if (_lastRemoved is not { } r) return;
            _history.Insert(Math.Min(r.Index, _history.Count), r.Entry);
            _lastRemoved = null;
            SaveHistory();
            RefreshHistoryView();
            UpdateRecommendation();
        });
    }

    // ───────────────────────── Aplicativos instalados ─────────────────────────

    private void DetectApps()
    {
        foreach (var app in RemoteApps.ById)
        {
            var current = _settings.GetPath(app);
            if (string.IsNullOrEmpty(current) || !File.Exists(current))
                _settings.SetPath(app, RemoteLauncher.Detect(app));
        }
        TrySaveSettings();
        UpdateFooter();
    }

    private void SetPath(RemoteApp app, string path)
    {
        _settings.SetPath(app, path);
        TrySaveSettings();
        UpdateFooter();
    }

    private void TrySaveSettings()
    {
        try { Storage.SaveSettings(_settings); } catch { }
    }

    private void UpdateFooter()
    {
        StatusPanel.Children.Clear();
        foreach (var app in RemoteApps.All)
        {
            bool ok = IsAvailable(app);
            var content = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 7 };
            content.Children.Add(new Ellipse { Width = 7, Height = 7, VerticalAlignment = VerticalAlignment.Center,
                                               Fill = ok ? Res("SuccessBrush") : Res("DangerBrush") });
            content.Children.Add(new TextBlock
            {
                Text = ok ? $"{app} pronto" : app == RemoteApp.RDP ? "RDP: instale o Remmina" : $"{app} não encontrado",
                FontSize = 12, Foreground = Res(ok ? "TextDimBrush" : "TextBrush"),
            });
            var button = new Button { Classes = { "f" }, Content = content, Padding = new Thickness(8, 4) };
            ToolTip.SetTip(button, ok ? _settings.GetPath(app) : app == RemoteApp.RDP
                ? "Instale o Remmina ou o FreeRDP (ex.: sudo apt install remmina)"
                : "Clique para localizar o executável");
            var target = app;
            button.Click += async (_, _) =>
            {
                if (target == RemoteApp.RDP) return;
                if (await BrowseExecutable(target) is { } path) SetPath(target, path);
            };
            StatusPanel.Children.Add(button);
        }
    }

    private async Task<string?> BrowseExecutable(RemoteApp app)
    {
        var files = await StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
        {
            Title = $"Localize o executável do {app}", AllowMultiple = false,
        });
        return files.Count > 0 ? files[0].TryGetLocalPath() : null;
    }

    private void DataFolder_Click(object? sender, RoutedEventArgs e)
    {
        try
        {
            Directory.CreateDirectory(Storage.Folder);
            RemoteLauncher.Open(Storage.Folder);
        }
        catch (Exception ex) { ShowToast($"Não foi possível abrir a pasta: {ex.Message}", error: true); }
    }

    // ───────────────────────── Aviso (toast) ─────────────────────────

    private void ShowToast(string message, bool error = false, string? icon = null, string? actionText = null, Action? action = null)
    {
        ToastText.Text = message;
        ToastIcon.Data = Geo(icon ?? (error ? "IconInfo" : "IconCheck"));
        ToastIcon.Fill = Res(error ? "DangerBrush" : "SuccessBrush");
        _toastAction = action;
        ToastAction.Content = actionText;
        ToastAction.IsVisible = actionText != null;
        Toast.IsVisible = true;
        _toastTimer.Stop();
        _toastTimer.Start();
    }

    private void HideToast()
    {
        _toastTimer.Stop();
        Toast.IsVisible = false;
        _toastAction = null;
    }

    private void ToastAction_Click(object? sender, RoutedEventArgs e)
    {
        var action = _toastAction;
        HideToast();
        action?.Invoke();
    }

    // ───────────────────────── Recursos ─────────────────────────

    private IBrush Res(string key) =>
        Application.Current!.TryGetResource(key, null, out var value) && value is IBrush b ? b : Brushes.Gray;

    private static Geometry Geo(string key) =>
        Application.Current!.TryGetResource(key, null, out var value) && value is Geometry g ? g : new StreamGeometry();

    private IBrush BrushFor(RemoteApp app) => app switch
    {
        RemoteApp.AnyDesk => Res("AnyBrush"),
        RemoteApp.TeamViewer => Res("TvBrush"),
        RemoteApp.RDP => Res("RdpBrush"),
        _ => Res("RustBrush"),
    };
}
