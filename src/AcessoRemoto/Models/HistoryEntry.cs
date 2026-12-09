using System.ComponentModel;
using System.Runtime.CompilerServices;
using System.Text.Json.Serialization;
using AcessoRemoto.Services;

namespace AcessoRemoto.Models;

/// <summary>Os nomes dos valores também são os nomes exibidos na interface.</summary>
public enum RemoteApp { AnyDesk, RustDesk, TeamViewer, RDP }

public static class RemoteApps
{
    /// <summary>Apps que conectam por ID numérico/alias, na ordem em que são tentados.</summary>
    public static readonly RemoteApp[] ById = { RemoteApp.AnyDesk, RemoteApp.RustDesk, RemoteApp.TeamViewer };

    public static readonly RemoteApp[] All = { RemoteApp.AnyDesk, RemoteApp.RustDesk, RemoteApp.TeamViewer, RemoteApp.RDP };

    /// <summary>RDP usa endereço de rede; os outros, ID.</summary>
    public static bool Accepts(this RemoteApp app, string target) =>
        app == RemoteApp.RDP ? IdFormat.IsAddress(target) : !IdFormat.IsAddress(target);
}

public sealed class HistoryEntry : INotifyPropertyChanged
{
    private string _remoteId = "";
    private string _name = "";
    private RemoteApp _app;
    private DateTime _lastAccess;
    private int _count;
    private bool _confirmed;
    private string? _group;

    public string RemoteId
    {
        get => _remoteId;
        set
        {
            _remoteId = value;
            Notify(); Notify(nameof(DisplayId)); Notify(nameof(IsAddress)); Notify(nameof(IsIdentifier));
        }
    }

    public string Name
    {
        get => _name;
        set { _name = value; Notify(); Notify(nameof(DisplayName)); }
    }

    public RemoteApp App
    {
        get => _app;
        set { _app = value; Notify(); Notify(nameof(AppName)); Notify(nameof(Initial)); }
    }

    public DateTime LastAccess
    {
        get => _lastAccess;
        set { _lastAccess = value; Notify(); Notify(nameof(When)); }
    }

    public int Count
    {
        get => _count;
        set { _count = value; Notify(); Notify(nameof(CountText)); }
    }

    /// <summary>O usuário confirmou que este ID funciona com <see cref="App"/>.</summary>
    public bool Confirmed
    {
        get => _confirmed;
        set { _confirmed = value; Notify(); }
    }

    /// <summary>Aba personalizada (cliente) em que o acesso está; null = só em "Últimos acessos".</summary>
    public string? Group
    {
        get => _group;
        set { _group = string.IsNullOrWhiteSpace(value) ? null : value.Trim(); Notify(); Notify(nameof(HasGroup)); }
    }

    [JsonIgnore] public bool HasGroup => _group != null;
    [JsonIgnore] public string DisplayId => IdFormat.Pretty(RemoteId);
    [JsonIgnore] public string DisplayName => string.IsNullOrWhiteSpace(Name) ? "Cliente sem nome" : Name;
    [JsonIgnore] public string When => LastAccess == default ? "importado" : IdFormat.Relative(LastAccess);
    [JsonIgnore] public string CountText => Count switch { 0 => "sem acessos", 1 => "1 acesso", _ => $"{Count} acessos" };
    [JsonIgnore] public string AppName => App.ToString();
    [JsonIgnore] public bool IsAddress => IdFormat.IsAddress(RemoteId);
    [JsonIgnore] public bool IsIdentifier => !IsAddress;

    [JsonIgnore]
    public string Initial => App switch
    {
        RemoteApp.AnyDesk => "A",
        RemoteApp.RustDesk => "R",
        RemoteApp.TeamViewer => "T",
        _ => "RDP",
    };

    public void RefreshTime() => Notify(nameof(When));

    public event PropertyChangedEventHandler? PropertyChanged;
    private void Notify([CallerMemberName] string? name = null) =>
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
}

public sealed class AppSettings
{
    public string? AnyDeskPath { get; set; }
    public string? RustDeskPath { get; set; }
    public string? TeamViewerPath { get; set; }

    /// <summary>Abas personalizadas, na ordem em que aparecem.</summary>
    public List<string> Groups { get; set; } = new();

    /// <summary>Aparência das abas (cor, texto, imagem), pelo nome da aba.</summary>
    public Dictionary<string, AcessoRemoto.Services.GroupLook> GroupLooks { get; set; } = new();

    /// <summary>Exibição do histórico: lista, grandes (blocos grandes) ou pequenos (blocos pequenos).</summary>
    public string ViewMode { get; set; } = "lista";

    /// <summary>Ordem: recentes, nome, app ou acessos.</summary>
    public string SortMode { get; set; } = "recentes";

    public string? GetPath(RemoteApp app) => app switch
    {
        RemoteApp.AnyDesk => AnyDeskPath,
        RemoteApp.RustDesk => RustDeskPath,
        RemoteApp.TeamViewer => TeamViewerPath,
        _ => RemoteLauncher.RdpPath,
    };

    public void SetPath(RemoteApp app, string? path)
    {
        switch (app)
        {
            case RemoteApp.AnyDesk: AnyDeskPath = path; break;
            case RemoteApp.RustDesk: RustDeskPath = path; break;
            case RemoteApp.TeamViewer: TeamViewerPath = path; break;
        }
    }
}
