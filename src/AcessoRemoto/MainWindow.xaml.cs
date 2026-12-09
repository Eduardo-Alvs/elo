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

    // Abas: null = "Últimos acessos" (todos)
    private string? _activeGroup;
    private HistoryEntry? _editing;
    private string? _editGroup;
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

        DetectApps();
        UpdateHistoryHeader();
        UpdateRecommendation();

        _toastTimer.Tick += (_, _) => HideToast();
        _clockTimer.Tick += (_, _) => { foreach (var h in _history) h.RefreshTime(); };
        _clockTimer.Start();

        Loaded += (_, _) => { IdBox.Focus(); CheckClipboard(); };
        Activated += (_, _) => CheckClipboard();
        StateChanged += (_, _) => OnStateChanged();
        PreviewKeyDown += Window_PreviewKeyDown;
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

        var entry = _history.FirstOrDefault(h => h.RemoteId.Equals(attempt.Id, StringComparison.OrdinalIgnoreCase));
        if (entry == null)
        {
            entry = new HistoryEntry { RemoteId = attempt.Id, App = attempt.App };
            // Conectou com uma aba aberta: a máquina nova entra nela.
            if (_activeGroup != null && SearchBox.Text.Trim().Length == 0) entry.Group = _activeGroup;
            _history.Insert(0, entry);
        }
        else
        {
            var index = _history.IndexOf(entry);
            if (index > 0) _history.Move(index, 0);
        }

        if (entry.App != attempt.App) entry.Confirmed = false;
        entry.App = attempt.App;
        if (!string.IsNullOrWhiteSpace(attempt.Name)) entry.Name = attempt.Name;
        entry.LastAccess = DateTime.Now;
        entry.Count++;
        SaveHistory();

        if (_lastAttempt == null || !_lastAttempt.Id.Equals(attempt.Id, StringComparison.OrdinalIgnoreCase))
            _tried.Clear();
        _tried.Add(attempt.App);
        _lastAttempt = attempt;
        ShowAttemptBanner(attempt, entry);
        if (attempt.App == RemoteApp.RDP && attempt.Password != null)
            ShowToast("No RDP, usuário e senha são digitados na janela do Windows.");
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
            entry.App = _lastAttempt.App;
            entry.Confirmed = true;
            SaveHistory();
        }
        HideAttemptBanner();
        ShowToast($"Anotado: {IdFormat.Pretty(_lastAttempt.Id)} usa {_lastAttempt.App}.", icon: "\uE73E");
        UpdateRecommendation();
    }

    private void TryOther_Click(object sender, RoutedEventArgs e)
    {
        if (_lastAttempt == null || AppOf(TryOtherButton) is not { } next) return;
        Connect(_lastAttempt with { App = next });
    }

    // ───────────────────────── Formulário ─────────────────────────

    private void IdBox_TextChanged(object sender, TextChangedEventArgs e)
    {
        UpdateRecommendation();
        if (IdBox.Text.Length > 0) ClipChip.Visibility = Visibility.Collapsed;
    }

    private void UpdateRecommendation()
    {
        var id = IdFormat.Normalize(IdBox.Text);
        var entry = id.Length > 0 ? Find(id) : null;

        if (entry != null)
        {
            _recommended = entry.App;
            HintDot.Fill = BrushFor(entry.App);
            HintText.Text = entry.Confirmed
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
        if (e.Key == Key.F2) { e.Handled = true; ConnectFromForm(RemoteApp.AnyDesk); }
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

    private void PasswordBox_PasswordChanged(object sender, RoutedEventArgs e) =>
        PasswordPlaceholder.Visibility = PasswordBox.Password.Length == 0 ? Visibility.Visible : Visibility.Collapsed;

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
        _history.FirstOrDefault(h => h.RemoteId.Equals(id, StringComparison.OrdinalIgnoreCase));

    private bool FilterHistory(object o)
    {
        var h = (HistoryEntry)o;
        var q = SearchBox?.Text.Trim() ?? "";

        // Com busca: procura em todas as abas.
        if (q.Length > 0)
        {
            var qId = IdFormat.Normalize(q);
            return h.Name.Contains(q, StringComparison.OrdinalIgnoreCase)
                   || h.RemoteId.Contains(qId, StringComparison.OrdinalIgnoreCase)
                   || h.RemoteId.Contains(q, StringComparison.OrdinalIgnoreCase)
                   || h.AppName.Contains(q, StringComparison.OrdinalIgnoreCase)
                   || (h.Group?.Contains(q, StringComparison.OrdinalIgnoreCase) ?? false);
        }

        return _activeGroup == null || string.Equals(h.Group, _activeGroup, StringComparison.OrdinalIgnoreCase);
    }

    private void SearchBox_TextChanged(object sender, TextChangedEventArgs e) => RefreshHistoryView();

    private void UpdateHistoryHeader()
    {
        bool searching = SearchBox.Text.Trim().Length > 0;
        var visible = _view.Cast<HistoryEntry>().ToList();

        string Summary(IReadOnlyCollection<HistoryEntry> items, string noun, string plural)
        {
            var perApp = RemoteApps.All
                .Select(a => (App: a, N: items.Count(h => h.App == a)))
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
        else if (_activeGroup != null)
        {
            HistoryTitle.Text = _activeGroup;
            HistoryCount.Text = visible.Count == 0 ? "Nenhuma máquina nesta aba" : Summary(visible, "máquina", "máquinas");
        }
        else
        {
            HistoryTitle.Text = "Histórico de conexões";
            HistoryCount.Text = _history.Count == 0 ? "Nenhum cliente salvo" : Summary(_history, "acesso", "acessos");
        }
        TabMenuButton.Visibility = _activeGroup != null && !searching ? Visibility.Visible : Visibility.Collapsed;
        HistoryList.Tag = _activeGroup != null && !searching ? "group" : null;

        EmptyState.Visibility = visible.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        (EmptyTitle.Text, EmptyText.Text) = searching
            ? ("Nada encontrado", "Nenhum acesso de nenhuma aba corresponde à busca.")
            : _activeGroup != null
                ? ("Nenhuma máquina aqui ainda",
                   "Conecte com esta aba aberta, ou use o botão ✎ de um acesso para movê-lo para cá.")
                : ("Nenhum acesso ainda", "As conexões feitas aparecem aqui, lembrando qual aplicativo funcionou.");

        RebuildTabs();
    }

    // ───────────────────────── Abas ─────────────────────────

    private void RebuildTabs()
    {
        bool searching = SearchBox.Text.Trim().Length > 0;
        TabsPanel.Children.Clear();
        TabsPanel.Children.Add(MakeTab(null, "Histórico de conexões", _history.Count, !searching && _activeGroup == null));
        foreach (var g in _settings.Groups)
        {
            int n = _history.Count(h => string.Equals(h.Group, g, StringComparison.OrdinalIgnoreCase));
            TabsPanel.Children.Add(MakeTab(g, g, n, !searching && string.Equals(_activeGroup, g, StringComparison.OrdinalIgnoreCase)));
        }

        var add = new Button
        {
            Style = (Style)FindResource("IconButton"),
            Content = "\uE710",
            FontSize = 12,
            Margin = new Thickness(4, 0, 0, 4),
            VerticalAlignment = VerticalAlignment.Center,
            ToolTip = "Nova aba (ex.: Padaria)",
        };
        System.Windows.Automation.AutomationProperties.SetName(add, "Nova aba");
        add.Click += (_, _) => OpenTabPopup(add, rename: false);
        TabsPanel.Children.Add(add);
    }

    private Button MakeTab(string? group, string label, int count, bool active)
    {
        var button = new Button
        {
            Style = (Style)FindResource("TabItemButton"),
            Tag = active ? "active" : null,
            Content = new StackPanel
            {
                Orientation = Orientation.Horizontal,
                Children =
                {
                    new TextBlock { Text = group == null ? "\uE81C" : "\uE8B7", FontSize = 11,
                                    FontFamily = (FontFamily)FindResource("Icons"), VerticalAlignment = VerticalAlignment.Center },
                    new TextBlock { Text = label, Margin = new Thickness(7, 0, 0, 0), MaxWidth = 180,
                                    TextTrimming = TextTrimming.CharacterEllipsis },
                    new TextBlock { Text = count.ToString(), Margin = new Thickness(7, 0, 0, 0), FontWeight = FontWeights.Normal,
                                    Foreground = (Brush)FindResource("TextFaintBrush") },
                },
            },
        };
        System.Windows.Automation.AutomationProperties.SetName(button, label);
        button.Click += (_, _) =>
        {
            _activeGroup = group;
            if (SearchBox.Text.Length > 0) SearchBox.Text = ""; // limpar a busca já atualiza a lista
            else RefreshHistoryView();
        };
        return button;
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
            ? "Ao excluir, as máquinas continuam no Histórico de conexões."
            : "Agrupe as máquinas de um cliente, como \"Padaria\".";
        TabNameBox.Text = rename ? _activeGroup ?? "" : "";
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
            _activeGroup = EnsureGroup(name);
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
            TrySaveSettings();
            SaveHistory();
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

        foreach (var h in moved) h.Group = null;
        if (index >= 0) _settings.Groups.RemoveAt(index);
        _activeGroup = null;
        TrySaveSettings();
        SaveHistory();
        TabPopup.IsOpen = false;
        RefreshHistoryView();

        ShowToast($"Aba \"{group}\" excluída. As máquinas continuam no Histórico.", icon: "\uE74D",
            actionText: "Desfazer", action: () =>
            {
                _settings.Groups.Insert(Math.Clamp(index, 0, _settings.Groups.Count), group);
                foreach (var h in moved) h.Group = group;
                _activeGroup = group;
                TrySaveSettings();
                SaveHistory();
                RefreshHistoryView();
            });
    }

    // ───────────────────────── Importar / exportar lista ─────────────────────────

    private void ListMenu_Click(object sender, RoutedEventArgs e)
    {
        ListPopup.PlacementTarget = ListMenuButton;
        ListPopup.HorizontalOffset = -(324 - ListMenuButton.ActualWidth) + 12;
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
        var dialog = new SaveFileDialog
        {
            Title = "Exportar lista de acessos",
            FileName = $"elo-acessos-{DateTime.Now:yyyy-MM-dd}.csv",
            Filter = "Planilha CSV (*.csv)|*.csv",
        };
        if (dialog.ShowDialog(this) != true) return;
        SaveCsv(dialog.FileName, CsvList.Export(_history), $"{_history.Count} acessos exportados.");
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
            Filter = "Planilha CSV (*.csv;*.txt)|*.csv;*.txt|Todos os arquivos (*.*)|*.*",
        };
        if (dialog.ShowDialog(this) != true) return;

        CsvList.ParseResult result;
        try { result = CsvList.Parse(CsvList.Load(dialog.FileName)); }
        catch (Exception ex) { ShowToast($"Não foi possível ler o arquivo: {ex.Message}", error: true); return; }

        int added = 0, updated = 0;
        foreach (var row in result.Rows)
        {
            var group = row.Group != null ? EnsureGroup(row.Group) : null;
            var entry = Find(row.Id);
            if (entry == null)
            {
                _history.Add(new HistoryEntry
                {
                    RemoteId = row.Id,
                    Name = row.Name,
                    Group = group,
                    App = row.App ?? (IdFormat.IsAddress(row.Id) ? RemoteApp.RDP : MostUsedApp()),
                    Confirmed = row.App != null,
                });
                added++;
            }
            else
            {
                if (row.Name.Length > 0) entry.Name = row.Name;
                if (group != null) entry.Group = group;
                if (row.App is { } app && app != entry.App) { entry.App = app; entry.Confirmed = true; }
                updated++;
            }
        }

        if (added + updated > 0)
        {
            SaveHistory();
            RefreshHistoryView();
        }

        var summary = $"{added} {(added == 1 ? "acesso importado" : "acessos importados")}" +
                      (updated > 0 ? $", {updated} atualizado{(updated == 1 ? "" : "s")}" : "") +
                      (result.Errors.Count > 0 ? $", {result.Errors.Count} com erro" : "") + ".";
        ShowToast(summary, error: added + updated == 0, icon: added + updated > 0 ? "\uE73E" : null);

        if (result.Errors.Count > 0)
        {
            var shown = result.Errors.Take(15).ToList();
            if (result.Errors.Count > shown.Count) shown.Add($"... e mais {result.Errors.Count - shown.Count}.");
            MessageBox.Show(this, "Estas linhas não foram importadas:\n\n" + string.Join("\n", shown) +
                            "\n\nColunas esperadas: aba;nome;id;aplicativo (só o id é obrigatório).\n" +
                            "Aplicativos aceitos: AnyDesk, RustDesk, TeamViewer, RDP.",
                            "Importar lista", MessageBoxButton.OK, MessageBoxImage.Warning);
        }
    }

    // ───────────────────────── Balão de edição ─────────────────────────

    private void OpenEditPopup(HistoryEntry h, UIElement target)
    {
        _editing = h;
        _editGroup = h.Group;
        EditSubtitle.Text = $"{h.DisplayId}  ·  {h.AppName}";
        EditNameBox.Text = h.Name;
        EditNewGroupBox.Text = "";
        BuildEditGroups();
        EditPopup.PlacementTarget = target;
        // Alinha a borda direita do balão (330 + margens de 12) com o botão.
        EditPopup.HorizontalOffset = -(354 - ((FrameworkElement)target).ActualWidth) + 12;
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
                _editGroup = g;
                EditNewGroupBox.Text = "";
                BuildEditGroups();
            };
            EditGroupsPanel.Children.Add(chip);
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

    private void SaveEdit()
    {
        if (_editing is not { } h) return;
        var newGroup = EditNewGroupBox.Text.Trim();
        if (newGroup.Length > 0) _editGroup = EnsureGroup(newGroup);

        h.Name = EditNameBox.Text.Trim();
        h.Group = _editGroup;
        SaveHistory();
        EditPopup.IsOpen = false;
        RefreshHistoryView();
        if (IdFormat.Normalize(IdBox.Text).Equals(h.RemoteId, StringComparison.OrdinalIgnoreCase))
        {
            NameBox.Text = h.Name;
            _autoName = h.Name;
            UpdateRecommendation();
        }
        ShowToast(h.Group == null ? $"{h.DisplayName} atualizado." : $"{h.DisplayName} salvo na aba {h.Group}.",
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
        if (EntryOf(sender) is { } h && AppOf(sender) is { } app)
            Connect(new Attempt(h.RemoteId, h.Name, null, app));
    }

    private void RowCopy_Click(object sender, RoutedEventArgs e)
    {
        if (EntryOf(sender) is not { } h) return;
        try
        {
            Clipboard.SetText(h.RemoteId);
            _dismissedClip = h.RemoteId;
            ShowToast($"ID {h.DisplayId} copiado.", icon: "\uE8C8");
        }
        catch { ShowToast("Não foi possível copiar.", error: true); }
    }

    private void RowEdit_Click(object sender, RoutedEventArgs e)
    {
        if (EntryOf(sender) is { } h) OpenEditPopup(h, (UIElement)sender);
    }

    private void RowDelete_Click(object sender, RoutedEventArgs e)
    {
        if (EntryOf(sender) is not { } h) return;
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

    // ───────────────────────── Executáveis ─────────────────────────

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
