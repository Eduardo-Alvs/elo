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

    private sealed record Attempt(string Id, string Name, string? Password, RemoteApp App);

    public MainWindow()
    {
        InitializeComponent();

        _settings = Storage.LoadSettings();
        _history = new ObservableCollection<HistoryEntry>(
            Storage.LoadHistory().OrderByDescending(h => h.LastAccess));
        _view = System.Windows.Data.CollectionViewSource.GetDefaultView(_history);
        _view.Filter = FilterHistory;
        HistoryList.ItemsSource = _view;
        _history.CollectionChanged += (_, _) => UpdateHistoryHeader();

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
        var q = SearchBox?.Text.Trim() ?? "";
        if (q.Length == 0) return true;
        var h = (HistoryEntry)o;
        var qId = IdFormat.Normalize(q);
        return h.Name.Contains(q, StringComparison.OrdinalIgnoreCase)
               || h.RemoteId.Contains(qId, StringComparison.OrdinalIgnoreCase)
               || h.AppName.Contains(q, StringComparison.OrdinalIgnoreCase)
               || h.RemoteId.Contains(q, StringComparison.OrdinalIgnoreCase);
    }

    private void SearchBox_TextChanged(object sender, TextChangedEventArgs e)
    {
        _view.Refresh();
        UpdateHistoryHeader();
    }

    private void UpdateHistoryHeader()
    {
        int total = _history.Count;
        var perApp = RemoteApps.All
            .Select(a => (App: a, N: _history.Count(h => h.App == a)))
            .Where(x => x.N > 0)
            .Select(x => $"{x.N} {x.App}");
        HistoryCount.Text = total == 0
            ? "Nenhum cliente salvo"
            : string.Join("  ·  ", perApp.Prepend($"{total} {(total == 1 ? "cliente" : "clientes")}"));

        bool searching = SearchBox.Text.Trim().Length > 0;
        bool empty = _view.IsEmpty;
        EmptyState.Visibility = empty ? Visibility.Visible : Visibility.Collapsed;
        EmptyTitle.Text = searching ? "Nada encontrado" : "Nenhum acesso ainda";
        EmptyText.Text = searching
            ? "Nenhum cliente corresponde à busca."
            : "As conexões feitas aparecem aqui, lembrando qual aplicativo funcionou.";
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
        if (EntryOf(sender) is not { } h) return;
        FillForm(h.RemoteId, keepName: false, name: h.Name);
        NameBox.Focus();
        NameBox.SelectAll();
        ShowToast("Edite o nome ao lado; ele é salvo ao sair do campo.", icon: "\uE70F");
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
