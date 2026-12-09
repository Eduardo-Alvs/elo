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
    private (HistoryEntry Entry, int Index)? _lastRemoved;
    private Action? _toastAction;
    private string? _dismissedClip;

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

    private void AnyDesk_Click(object sender, RoutedEventArgs e) => ConnectFromForm(RemoteApp.AnyDesk);
    private void RustDesk_Click(object sender, RoutedEventArgs e) => ConnectFromForm(RemoteApp.RustDesk);

    private void ConnectFromForm(RemoteApp app)
    {
        var id = IdFormat.Normalize(IdBox.Text);
        if (!IdFormat.IsValid(id))
        {
            ShowToast(id.Length == 0 ? "Informe o ID do cliente." : "ID inválido. Use apenas letras, números, @ . _ -",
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

        _lastAttempt = attempt;
        ShowAttemptBanner(attempt, entry);
        UpdateRecommendation();
        HistoryList.ScrollIntoView(entry);
    }

    private string? EnsureExecutable(RemoteApp app)
    {
        var path = app == RemoteApp.AnyDesk ? _settings.AnyDeskPath : _settings.RustDeskPath;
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
        var other = Other(attempt.App);
        AttemptDot.Fill = BrushFor(attempt.App);
        AttemptText.Text = $"Abrindo {attempt.App} → {IdFormat.Pretty(attempt.Id)}" +
                           (string.IsNullOrWhiteSpace(entry.Name) ? "" : $"  ({entry.Name})");
        TryOtherText.Text = $"Não, tentar {other}";
        AttemptBanner.Visibility = Visibility.Visible;
        AttemptBanner.BeginAnimation(OpacityProperty, new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(220)));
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
        AttemptBanner.Visibility = Visibility.Collapsed;
        ShowToast($"Anotado: {IdFormat.Pretty(_lastAttempt.Id)} usa {_lastAttempt.App}.", icon: "\uE73E");
        UpdateRecommendation();
    }

    private void TryOther_Click(object sender, RoutedEventArgs e)
    {
        if (_lastAttempt == null) return;
        Connect(_lastAttempt with { App = Other(_lastAttempt.App) });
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
            if (string.IsNullOrWhiteSpace(NameBox.Text)) NameBox.Text = entry.Name;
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
            HintText.Text = $"ID novo. Tente o {_recommended}; se não conectar, use o outro.";
        }
        else
        {
            _recommended = MostUsedApp();
            HintDot.Fill = (Brush)FindResource("TextFaintBrush");
            HintText.Text = "Digite ou cole o ID para começar.";
        }

        bool show = id.Length > 0;
        AnyRec.Visibility = show && _recommended == RemoteApp.AnyDesk ? Visibility.Visible : Visibility.Collapsed;
        RustRec.Visibility = show && _recommended == RemoteApp.RustDesk ? Visibility.Visible : Visibility.Collapsed;
    }

    private RemoteApp MostUsedApp()
    {
        var pool = _history.Where(h => h.Confirmed).ToList();
        if (pool.Count == 0) pool = _history.ToList();
        if (pool.Count == 0) return RemoteApp.AnyDesk;
        return pool.Count(h => h.App == RemoteApp.RustDesk) > pool.Count(h => h.App == RemoteApp.AnyDesk)
            ? RemoteApp.RustDesk
            : RemoteApp.AnyDesk;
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
        else if (e.Key == Key.Escape && AttemptBanner.Visibility == Visibility.Visible)
        {
            e.Handled = true;
            AttemptBanner.Visibility = Visibility.Collapsed;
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
        if (!keepName) NameBox.Text = name ?? "";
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
               || h.AppName.Contains(q, StringComparison.OrdinalIgnoreCase);
    }

    private void SearchBox_TextChanged(object sender, TextChangedEventArgs e)
    {
        _view.Refresh();
        UpdateHistoryHeader();
    }

    private void UpdateHistoryHeader()
    {
        int total = _history.Count;
        int any = _history.Count(h => h.App == RemoteApp.AnyDesk);
        HistoryCount.Text = total == 0
            ? "Nenhum cliente salvo"
            : $"{total} {(total == 1 ? "cliente" : "clientes")}  ·  {any} AnyDesk  ·  {total - any} RustDesk";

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

    private void RowAnyDesk_Click(object sender, RoutedEventArgs e)
    {
        if (EntryOf(sender) is { } h) Connect(new Attempt(h.RemoteId, h.Name, null, RemoteApp.AnyDesk));
    }

    private void RowRustDesk_Click(object sender, RoutedEventArgs e)
    {
        if (EntryOf(sender) is { } h) Connect(new Attempt(h.RemoteId, h.Name, null, RemoteApp.RustDesk));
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
        foreach (var app in new[] { RemoteApp.AnyDesk, RemoteApp.RustDesk })
        {
            var current = app == RemoteApp.AnyDesk ? _settings.AnyDeskPath : _settings.RustDeskPath;
            if (string.IsNullOrEmpty(current) || !File.Exists(current))
            {
                var found = RemoteLauncher.Detect(app);
                if (app == RemoteApp.AnyDesk) _settings.AnyDeskPath = found;
                else _settings.RustDeskPath = found;
            }
        }
        TrySaveSettings();
        UpdateFooter();
    }

    private void SetPath(RemoteApp app, string path)
    {
        if (app == RemoteApp.AnyDesk) _settings.AnyDeskPath = path;
        else _settings.RustDeskPath = path;
        TrySaveSettings();
        UpdateFooter();
    }

    private void TrySaveSettings()
    {
        try { Storage.SaveSettings(_settings); } catch { }
    }

    private void UpdateFooter()
    {
        SetStatus(AnyStatus, AnyStatusDot, AnyStatusText, RemoteApp.AnyDesk, _settings.AnyDeskPath);
        SetStatus(RustStatus, RustStatusDot, RustStatusText, RemoteApp.RustDesk, _settings.RustDeskPath);
    }

    private void SetStatus(Button button, System.Windows.Shapes.Ellipse dot, TextBlock text, RemoteApp app, string? path)
    {
        bool ok = !string.IsNullOrEmpty(path) && File.Exists(path);
        dot.Fill = (Brush)FindResource(ok ? "SuccessBrush" : "DangerBrush");
        text.Text = ok ? $"{app} pronto" : $"{app} não encontrado — clique para localizar";
        button.ToolTip = ok ? $"{path}\nClique para escolher outro executável." : "Clique para localizar o executável.";
    }

    private void AnyStatus_Click(object sender, RoutedEventArgs e) => ChooseExecutable(RemoteApp.AnyDesk);
    private void RustStatus_Click(object sender, RoutedEventArgs e) => ChooseExecutable(RemoteApp.RustDesk);

    private void ChooseExecutable(RemoteApp app)
    {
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
            FileName = app == RemoteApp.AnyDesk ? "AnyDesk.exe" : "rustdesk.exe",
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

    private static RemoteApp Other(RemoteApp app) => app == RemoteApp.AnyDesk ? RemoteApp.RustDesk : RemoteApp.AnyDesk;

    private Brush BrushFor(RemoteApp app) => (Brush)FindResource(app == RemoteApp.AnyDesk ? "AnyBrush" : "RustBrush");
}
