using System.IO;
using System.Text.Json;
using System.Text.Json.Serialization;
using AcessoRemoto.Models;

namespace AcessoRemoto.Services;

public static class Storage
{
    public static readonly string Folder =
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "AcessoRemoto");

    private static string HistoryFile => Path.Combine(Folder, "historico.json");
    private static string SettingsFile => Path.Combine(Folder, "config.json");

    private static readonly JsonSerializerOptions Options = new()
    {
        WriteIndented = true,
        Converters = { new JsonStringEnumConverter() },
    };

    public static List<HistoryEntry> LoadHistory() =>
        Read<List<HistoryEntry>>(HistoryFile) ?? new List<HistoryEntry>();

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
