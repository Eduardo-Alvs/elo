using System.ComponentModel;
using System.Runtime.CompilerServices;
using System.Text.Json.Serialization;
using AcessoRemoto.Services;

namespace AcessoRemoto.Models;

public enum RemoteApp { AnyDesk, RustDesk }

public sealed class HistoryEntry : INotifyPropertyChanged
{
    private string _remoteId = "";
    private string _name = "";
    private RemoteApp _app;
    private DateTime _lastAccess;
    private int _count;
    private bool _confirmed;

    public string RemoteId
    {
        get => _remoteId;
        set { _remoteId = value; Notify(); Notify(nameof(DisplayId)); }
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

    [JsonIgnore] public string DisplayId => IdFormat.Pretty(RemoteId);
    [JsonIgnore] public string DisplayName => string.IsNullOrWhiteSpace(Name) ? "Cliente sem nome" : Name;
    [JsonIgnore] public string When => IdFormat.Relative(LastAccess);
    [JsonIgnore] public string CountText => Count == 1 ? "1 acesso" : $"{Count} acessos";
    [JsonIgnore] public string AppName => App.ToString();
    [JsonIgnore] public string Initial => App == RemoteApp.AnyDesk ? "A" : "R";

    public void RefreshTime() => Notify(nameof(When));

    public event PropertyChangedEventHandler? PropertyChanged;
    private void Notify([CallerMemberName] string? name = null) =>
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
}

public sealed class AppSettings
{
    public string? AnyDeskPath { get; set; }
    public string? RustDeskPath { get; set; }
}
