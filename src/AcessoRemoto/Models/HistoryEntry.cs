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
            // Perfil de um ID só: o ID acompanha. (Com vários, use SetIds/Use/Select.)
            if (Ids.Count <= 1 && value.Length > 0) { Ids.Clear(); Ids[_app] = value; NotifyIds(); }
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
        set
        {
            if (Ids.Count > 1 && Ids.ContainsKey(value)) { Select(value); return; }
            _app = value;
            if (Ids.Count <= 1 && _remoteId.Length > 0) { Ids.Clear(); Ids[value] = _remoteId; NotifyIds(); }
            Notify(); Notify(nameof(AppName)); Notify(nameof(Initial));
        }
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
        set { _group = string.IsNullOrWhiteSpace(value) ? null : value.Trim(); Notify(); Notify(nameof(HasGroup)); Notify(nameof(GroupLabel)); }
    }

    /// <summary>
    /// IDs da mesma máquina em cada aplicativo (ex.: AnyDesk e RustDesk do mesmo PDV).
    /// <see cref="RemoteId"/> e <see cref="App"/> são o ID em uso no momento.
    /// </summary>
    public Dictionary<RemoteApp, string> Ids { get; set; } = new();

    /// <summary>Garante que o ID em uso está em <see cref="Ids"/> (históricos de versões antigas não têm Ids).</summary>
    public void Normalize()
    {
        if (RemoteId.Length > 0 && !Ids.ContainsKey(App)) Ids[App] = RemoteId;
        if (Ids.Count > 0 && !Ids.ContainsKey(App)) Select(Ids.Keys.First());
        NotifyIds();
    }

    /// <summary>Senha de cada ID, criptografada (ver <see cref="Secrets"/>).</summary>
    public Dictionary<RemoteApp, string> Passwords { get; set; } = new();

    public string? PasswordFor(RemoteApp app) => Passwords.TryGetValue(app, out var p) ? Secrets.Reveal(p) : null;

    public bool HasPassword(RemoteApp app) => Passwords.ContainsKey(app);

    /// <summary>Guarda (ou apaga, com vazio) a senha do ID deste aplicativo.</summary>
    public void SetPassword(RemoteApp app, string? plain)
    {
        if (string.IsNullOrEmpty(plain)) Passwords.Remove(app);
        else Passwords[app] = Secrets.Protect(plain);
        NotifyIds();
    }

    /// <summary>Senhas de aplicativos que o perfil não tem mais.</summary>
    private void DropOrphanPasswords()
    {
        foreach (var app in Passwords.Keys.Where(a => !Ids.ContainsKey(a)).ToList()) Passwords.Remove(app);
    }

    [JsonIgnore] public bool IsMulti => Ids.Count > 1;

    /// <summary>Os IDs na ordem dos aplicativos, com o que está em uso marcado.</summary>
    [JsonIgnore]
    public IReadOnlyList<IdLink> Links => RemoteApps.All
        .Where(Ids.ContainsKey)
        .Select(a => new IdLink(this, a, Ids[a], a == App, HasPassword(a)))
        .ToList();

    public string? IdFor(RemoteApp app) => Ids.TryGetValue(app, out var id) ? id : null;

    public bool HasId(string id) =>
        RemoteId.Equals(id, StringComparison.OrdinalIgnoreCase) ||
        Ids.Values.Any(v => v.Equals(id, StringComparison.OrdinalIgnoreCase));

    /// <summary>Aplicativo a que o ID pertence neste perfil, se estiver nele.</summary>
    public RemoteApp? AppOf(string id) =>
        Ids.Where(kv => kv.Value.Equals(id, StringComparison.OrdinalIgnoreCase))
           .Select(kv => (RemoteApp?)kv.Key).FirstOrDefault();

    [JsonIgnore] public IEnumerable<string> AllIds => Ids.Values.Append(RemoteId).Where(i => i.Length > 0).Distinct(StringComparer.OrdinalIgnoreCase);

    /// <summary>Troca o ID em uso para o do aplicativo indicado (se o perfil tiver um).</summary>
    public bool Select(RemoteApp app)
    {
        if (!Ids.TryGetValue(app, out var id)) return false;
        _app = app; _remoteId = id;
        Notify(nameof(App)); Notify(nameof(AppName)); Notify(nameof(Initial));
        Notify(nameof(RemoteId)); Notify(nameof(DisplayId)); Notify(nameof(IsAddress)); Notify(nameof(IsIdentifier));
        NotifyIds();
        return true;
    }

    /// <summary>
    /// Registra que o ID foi aberto no aplicativo. Num perfil de um ID só, o app passa a ser esse
    /// (o "tentar o próximo"). Num perfil com vários, só acrescenta o app se ele ainda não tiver ID.
    /// </summary>
    public void Use(RemoteApp app, string id)
    {
        if (Ids.Count <= 1) { Ids.Clear(); Ids[app] = id; }
        else if (!Ids.ContainsKey(app)) Ids[app] = id;
        else if (AppOf(id) is { } owner && owner != app) return; // ID de outro app testado neste: não mistura
        else Ids[app] = id;
        DropOrphanPasswords();
        Select(app);
    }

    /// <summary>Define todos os IDs de uma vez (editor e importação). Mantém o app em uso se ele continuar.</summary>
    public void SetIds(IDictionary<RemoteApp, string> ids, RemoteApp? prefer = null)
    {
        if (ids.Count == 0) return;
        Ids = new Dictionary<RemoteApp, string>(ids);
        DropOrphanPasswords();
        var app = prefer is { } p && Ids.ContainsKey(p) ? p
                : Ids.ContainsKey(App) ? App
                : RemoteApps.All.First(Ids.ContainsKey);
        Select(app);
    }

    private void NotifyIds() { Notify(nameof(Ids)); Notify(nameof(Links)); Notify(nameof(IsMulti)); }

    private string? _branch;

    /// <summary>Filial dentro da aba (ex.: aba "Santa Maria", filial "Matriz"); null = sem filial.</summary>
    public string? Branch
    {
        get => _branch;
        set { _branch = string.IsNullOrWhiteSpace(value) ? null : value.Trim(); Notify(); Notify(nameof(HasBranch)); Notify(nameof(GroupLabel)); }
    }

    [JsonIgnore] public bool HasBranch => _branch != null;

    /// <summary>"Santa Maria › Matriz", para a busca e o histórico.</summary>
    [JsonIgnore] public string? GroupLabel => _group == null ? null : _branch == null ? _group : $"{_group} › {_branch}";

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

/// <summary>Um dos IDs de um perfil, para os botões de troca.</summary>
public sealed record IdLink(HistoryEntry Entry, RemoteApp App, string Id, bool IsActive, bool HasPassword)
{
    public string DisplayId => IdFormat.Pretty(Id);
    public string AppName => App.ToString();
}

public sealed class AppSettings
{
    public string? AnyDeskPath { get; set; }
    public string? RustDeskPath { get; set; }
    public string? TeamViewerPath { get; set; }

    /// <summary>Abas personalizadas, na ordem em que aparecem.</summary>
    public List<string> Groups { get; set; } = new();

    /// <summary>Filiais de cada aba, na ordem em que aparecem (chave: nome da aba).</summary>
    public Dictionary<string, List<string>> Branches { get; set; } = new();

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
