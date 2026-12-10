using System.IO;
using System.Text.Json;
using System.Text.Json.Serialization;
using AcessoRemoto.Models;

namespace AcessoRemoto.Services;

public static class Storage
{
    /// <summary>
    /// %APPDATA%\AcessoRemoto (nome mantido para preservar o histórico de versões anteriores),
    /// ou a pasta indicada com --data &lt;pasta&gt; (ex.: para levar o histórico num pendrive).
    /// </summary>
    public static readonly string Folder = ResolveFolder();

    /// <summary>Pasta escolhida com --data (o Elo aberto normalmente usa outra).</summary>
    public static bool IsCustomFolder =>
        Environment.GetCommandLineArgs().Any(a => a.Equals("--data", StringComparison.OrdinalIgnoreCase));

    private static string ResolveFolder()
    {
        var args = Environment.GetCommandLineArgs();
        int i = Array.FindIndex(args, a => a.Equals("--data", StringComparison.OrdinalIgnoreCase));
        if (i >= 0 && i + 1 < args.Length && !string.IsNullOrWhiteSpace(args[i + 1]))
            return Path.GetFullPath(args[i + 1]);
        // Windows: %APPDATA%\AcessoRemoto. Linux: ~/.config/elo (ou $XDG_CONFIG_HOME/elo).
        return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
                            OperatingSystem.IsWindows() ? "AcessoRemoto" : "elo");
    }

    private static string HistoryFile => Path.Combine(Folder, "historico.json");
    private static string SettingsFile => Path.Combine(Folder, "config.json");

    private static readonly JsonSerializerOptions Options = new()
    {
        WriteIndented = true,
        Converters = { new JsonStringEnumConverter() },
    };

    public static List<HistoryEntry> LoadHistory()
    {
        var list = Read<List<HistoryEntry>>(HistoryFile) ?? new List<HistoryEntry>();
        foreach (var h in list) h.Normalize();
        return list;
    }

    public static void SaveHistory(IEnumerable<HistoryEntry> entries) => Write(HistoryFile, entries.ToList());

    public static AppSettings LoadSettings() => Read<AppSettings>(SettingsFile) ?? new AppSettings();

    public static void SaveSettings(AppSettings settings) => Write(SettingsFile, settings);

    private static T? Read<T>(string file)
    {
        try
        {
            return File.Exists(file) ? JsonSerializer.Deserialize<T>(File.ReadAllText(file), Options) : default;
        }
        catch
        {
            // Arquivo corrompido: guarda uma cópia e começa do zero em vez de travar o app.
            try { File.Copy(file, file + ".bak", overwrite: true); } catch { }
            return default;
        }
    }

    private static void Write<T>(string file, T value)
    {
        Directory.CreateDirectory(Folder);
        var tmp = file + ".tmp";
        File.WriteAllText(tmp, JsonSerializer.Serialize(value, Options));
        File.Move(tmp, file, overwrite: true);
    }
}
