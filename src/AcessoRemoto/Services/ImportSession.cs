using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.CompilerServices;
using AcessoRemoto.Models;

namespace AcessoRemoto.Services;

/// <summary>Uma conexão encontrada no AnyDesk/RustDesk, como aparece na lista do Importador.</summary>
public sealed class ImportItem : INotifyPropertyChanged
{
    private string _name;
    private string? _client;
    private bool _selected;

    public ImportItem(LocalScan.Found found, bool inElo)
    {
        Found = found;
        _name = found.Name;
        InElo = inElo;
    }

    public LocalScan.Found Found { get; }
    public RemoteApp App => Found.App;
    public string AppName => Found.App.ToString();
    public string Id => Found.Id;
    public string DisplayId => IdFormat.Pretty(Found.Id);
    public bool InElo { get; }

    /// <summary>"Windows · ontem, 14:20" — o que se sabe da máquina.</summary>
    public string Details
    {
        get
        {
            var parts = new List<string>();
            if (Found.Platform != null) parts.Add(Found.Platform);
            parts.Add(Found.LastSeen is { } d ? IdFormat.Relative(d) : "sem data");
            if (InElo) parts.Add("já está no Elo");
            return string.Join("  ·  ", parts);
        }
    }

    /// <summary>Nome da máquina; editável no modo "por cliente".</summary>
    public string Name
    {
        get => _name;
        set { _name = value ?? ""; Notify(); }
    }

    /// <summary>Cliente (aba) escolhido; null = sem cliente.</summary>
    public string? Client
    {
        get => _client;
        set { _client = string.IsNullOrWhiteSpace(value) ? null : value.Trim(); Notify(); Notify(nameof(HasClient)); Notify(nameof(ClientText)); }
    }

    public bool HasClient => _client != null;
    public string ClientText => _client ?? "sem cliente";

    public bool Selected
    {
        get => _selected;
        set { if (_selected == value) return; _selected = value; Notify(); }
    }

    public bool Matches(string query)
    {
        if (string.IsNullOrWhiteSpace(query)) return true;
        var q = query.Trim();
        var digits = IdFormat.Normalize(q);
        return Name.Contains(q, StringComparison.CurrentCultureIgnoreCase) ||
               (Client?.Contains(q, StringComparison.CurrentCultureIgnoreCase) ?? false) ||
               (Found.Platform?.Contains(q, StringComparison.CurrentCultureIgnoreCase) ?? false) ||
               (digits.Length > 0 && Id.Contains(digits, StringComparison.OrdinalIgnoreCase));
    }

    public event PropertyChangedEventHandler? PropertyChanged;
    private void Notify([CallerMemberName] string? p = null) => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(p));
}

/// <summary>Para onde o Importador grava: o histórico do Elo aberto ou os arquivos em disco.</summary>
public interface IImportTarget
{
    IReadOnlyCollection<string> ExistingIds { get; }
    IReadOnlyList<string> Groups { get; }

    /// <summary>Grava as conexões. <paramref name="group"/> vem por item (null = sem aba).</summary>
    ImportSession.Summary Apply(IReadOnlyList<(LocalScan.Found Found, string Name, string? Group)> items);
}

public static class ImportSession
{
    public const string DefaultGroup = "Organizar";

    public sealed record Summary(int Added, int Updated, IReadOnlyDictionary<string, int> PerGroup);

    public static List<ImportItem> Scan(IImportTarget target, out LocalScan.Result result)
    {
        result = LocalScan.Run();
        var known = new HashSet<string>(target.ExistingIds, StringComparer.OrdinalIgnoreCase);
        return result.Items.Select(f => new ImportItem(f, known.Contains(f.Id))).ToList();
    }

    /// <summary>Grava no histórico e nas abas; usado pelos dois alvos.</summary>
    public static Summary Apply(IList<HistoryEntry> history, List<string> groups,
                                IReadOnlyList<(LocalScan.Found Found, string Name, string? Group)> items)
    {
        int added = 0, updated = 0;
        var perGroup = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        foreach (var (found, name, group) in items)
        {
            string? g = null;
            if (!string.IsNullOrWhiteSpace(group))
            {
                g = groups.FirstOrDefault(x => x.Equals(group.Trim(), StringComparison.OrdinalIgnoreCase));
                if (g == null) { g = group.Trim(); groups.Add(g); }
            }

            var r = LocalScan.Merge(history, new[] { found with { Name = name.Trim() } }, g);
            added += r.Added;
            updated += r.Updated;
            var key = g ?? "";
            perGroup[key] = perGroup.GetValueOrDefault(key) + 1;
        }
        return new Summary(added, updated, perGroup);
    }

    /// <summary>Outras cópias do Elo abertas (que gravariam o histórico por cima).</summary>
    public static List<Process> OtherEloProcesses()
    {
        int me = Environment.ProcessId;
        var names = OperatingSystem.IsWindows() ? new[] { "Elo", "AcessoRemoto" } : new[] { "elo" };
        var list = new List<Process>();
        foreach (var n in names)
        {
            try { list.AddRange(Process.GetProcessesByName(n).Where(p => p.Id != me)); }
            catch (InvalidOperationException) { }
        }
        return list;
    }

    /// <summary>Pede às outras cópias do Elo para fechar (elas salvam o histórico ao fechar).</summary>
    public static bool CloseOtherElo(int timeoutMs = 6000)
    {
        foreach (var p in OtherEloProcesses())
        {
            try
            {
                if (OperatingSystem.IsWindows()) p.CloseMainWindow();
                else Process.Start("kill", ["-TERM", p.Id.ToString()])?.WaitForExit(2000);
                p.WaitForExit(timeoutMs);
            }
            catch (Exception) { }
        }
        return OtherEloProcesses().Count == 0;
    }
}

/// <summary>Alvo em disco: o Importador aberto sozinho (Elo-Importador.exe / elo --importar).</summary>
public sealed class StorageImportTarget : IImportTarget
{
    private readonly List<string> _ids;
    private readonly List<string> _groups;

    public StorageImportTarget()
    {
        _ids = Storage.LoadHistory().SelectMany(h => h.AllIds).ToList();
        _groups = Storage.LoadSettings().Groups.ToList();
    }

    public IReadOnlyCollection<string> ExistingIds => _ids;
    public IReadOnlyList<string> Groups => _groups;

    public ImportSession.Summary Apply(IReadOnlyList<(LocalScan.Found Found, string Name, string? Group)> items)
    {
        // Relê na hora de gravar: o Elo pode ter sido usado enquanto o Importador estava aberto.
        var history = Storage.LoadHistory();
        var settings = Storage.LoadSettings();
        var summary = ImportSession.Apply(history, settings.Groups, items);
        Storage.SaveHistory(history);
        Storage.SaveSettings(settings);
        return summary;
    }
}
