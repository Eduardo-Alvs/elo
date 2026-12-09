using System.Globalization;
using System.IO;
using System.Text;
using System.Text.RegularExpressions;
using AcessoRemoto.Models;

namespace AcessoRemoto.Services;

/// <summary>
/// Procura, nos arquivos do próprio AnyDesk e RustDesk deste computador, os IDs em que
/// o usuário já se conectou. Só lê: nada é alterado nos apps e nenhuma senha é importada.
///
/// RustDesk: uma pasta "peers" com um arquivo &lt;id&gt;.toml por computador acessado,
///   com apelido ([options] alias), nome do computador e sistema ([info]).
///   A data de modificação do arquivo é a do último acesso.
/// AnyDesk: user.conf, chave ad.roster.items ("id,id,apelido,;..."), na ordem dos recentes.
///   Datas, quando houver, vêm do log (ad.trace / anydesk.trace), que guarda só os últimos dias.
/// </summary>
public static class LocalScan
{
    public sealed record Found(RemoteApp App, string Id, string Name, string? Platform,
                               DateTime? LastSeen, int Order);

    public sealed record Result(List<Found> Items, List<string> Sources);

    /// <summary>
    /// Só para demonstração e testes (--scan-from): procura em &lt;pasta&gt;/RustDesk/config/peers
    /// e &lt;pasta&gt;/AnyDesk em vez das pastas reais do usuário.
    /// </summary>
    public static string? RootOverride { get; set; }

    public static Result Run()
    {
        var sources = new List<string>();
        var items = new List<Found>();
        items.AddRange(ScanRustDesk(sources));
        items.AddRange(ScanAnyDesk(sources));

        // Mesmo ID visto nos dois apps (raro): fica o que tem nome, depois o mais recente.
        var merged = items
            .GroupBy(f => f.Id, StringComparer.OrdinalIgnoreCase)
            .Select(g => g.OrderByDescending(f => f.Name.Length > 0)
                          .ThenByDescending(f => f.LastSeen ?? DateTime.MinValue).First())
            .OrderByDescending(f => f.LastSeen ?? DateTime.MinValue)
            .ThenBy(f => f.Order)
            .ToList();
        return new Result(merged, sources);
    }

    // ───────────────────────── RustDesk ─────────────────────────

    private static IEnumerable<string> RustDeskPeerDirs()
    {
        string home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        if (RootOverride != null)
        {
            yield return Path.Combine(RootOverride, "RustDesk", "config", "peers");
        }
        else if (OperatingSystem.IsWindows())
        {
            yield return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
                                      "RustDesk", "config", "peers");
        }
        else if (OperatingSystem.IsMacOS())
        {
            yield return Path.Combine(home, "Library", "Preferences", "com.carriez.RustDesk", "peers");
        }
        else
        {
            string config = Environment.GetEnvironmentVariable("XDG_CONFIG_HOME") is { Length: > 0 } x
                ? x : Path.Combine(home, ".config");
            yield return Path.Combine(config, "rustdesk", "peers");
            yield return Path.Combine(home, ".var", "app", "com.rustdesk.RustDesk", "config", "rustdesk", "peers");
        }
    }

    private static List<Found> ScanRustDesk(List<string> sources)
    {
        var list = new List<Found>();
        foreach (var dir in RustDeskPeerDirs().Distinct())
        {
            if (!Directory.Exists(dir)) continue;
            int before = list.Count;
            foreach (var file in SafeFiles(dir, "*.toml"))
            {
                var id = Path.GetFileNameWithoutExtension(file).Trim();
                if (!IdFormat.IsValid(id) || IdFormat.IsAddress(id)) continue;
                try
                {
                    var toml = ReadToml(file);
                    toml.TryGetValue("options.alias", out var alias);
                    toml.TryGetValue("info.hostname", out var host);
                    toml.TryGetValue("info.platform", out var platform);
                    var name = !string.IsNullOrWhiteSpace(alias) ? alias.Trim()
                             : !string.IsNullOrWhiteSpace(host) ? host.Trim() : "";
                    list.Add(new Found(RemoteApp.RustDesk, id, name,
                        string.IsNullOrWhiteSpace(platform) ? null : platform.Trim(),
                        File.GetLastWriteTime(file), list.Count));
                }
                catch (IOException) { }
                catch (UnauthorizedAccessException) { }
            }
            if (list.Count > before) sources.Add(dir);
        }
        return list;
    }

    /// <summary>Lê só o que interessa do TOML: pares chave = 'texto' ou "texto", com a seção como prefixo.</summary>
    internal static Dictionary<string, string> ReadToml(string file)
    {
        var map = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        string section = "";
        foreach (var raw in File.ReadLines(file))
        {
            var line = raw.Trim();
            if (line.StartsWith('[') && line.EndsWith(']') && !line.StartsWith("[["))
            {
                section = line[1..^1].Trim();
                continue;
            }
            int eq = line.IndexOf('=');
            if (eq <= 0) continue;
            var key = line[..eq].Trim().Trim('"', '\'');
            var value = line[(eq + 1)..].Trim();
            string? text = null;
            if (value.Length >= 2 && value[0] == '\'' && value.LastIndexOf('\'') > 0)
                text = value[1..value.LastIndexOf('\'')];
            else if (value.Length >= 2 && value[0] == '"' && value.LastIndexOf('"') > 0)
                text = Unescape(value[1..value.LastIndexOf('"')]);
            if (text != null) map[section.Length > 0 ? section + "." + key : key] = text;
        }
        return map;
    }

    private static string Unescape(string s)
    {
        if (!s.Contains('\\')) return s;
        var sb = new StringBuilder();
        for (int i = 0; i < s.Length; i++)
        {
            if (s[i] != '\\' || i + 1 >= s.Length) { sb.Append(s[i]); continue; }
            char c = s[++i];
            switch (c)
            {
                case 'n': sb.Append('\n'); break;
                case 't': sb.Append('\t'); break;
                case 'u' when i + 4 < s.Length &&
                              int.TryParse(s.AsSpan(i + 1, 4), NumberStyles.HexNumber, null, out var u):
                    sb.Append((char)u); i += 4; break;
                default: sb.Append(c); break;
            }
        }
        return sb.ToString();
    }

    // ───────────────────────── AnyDesk ─────────────────────────

    private static IEnumerable<string> AnyDeskDirs()
    {
        string home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        var roots = new List<string>();
        if (RootOverride != null)
        {
            roots.AddRange(SafeDirs(RootOverride, "AnyDesk*"));
        }
        else if (OperatingSystem.IsWindows())
        {
            var appData = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
            // "AnyDesk" e clientes personalizados ("AnyDesk-xxxx").
            roots.AddRange(SafeDirs(appData, "AnyDesk*"));
        }
        else if (OperatingSystem.IsMacOS())
        {
            roots.Add(Path.Combine(home, "Library", "Application Support", "AnyDesk"));
        }
        else
        {
            roots.Add(Path.Combine(home, ".anydesk"));
            roots.Add(Path.Combine(home, ".var", "app", "com.anydesk.Anydesk", "data", ".anydesk"));
        }

        foreach (var root in roots)
        {
            yield return root;
            foreach (var sub in SafeDirs(root, "ad_*")) yield return sub;
        }
    }

    private static readonly Regex TraceConnect = new(
        @"(\d{4}-\d{2}-\d{2} \d{2}:\d{2}:\d{2}).*?(?:connection request for address|connecting to client id[^:]*:)\s*([A-Za-z0-9@._\-]+?)\.?\s*$",
        RegexOptions.Compiled | RegexOptions.IgnoreCase);

    private static List<Found> ScanAnyDesk(List<string> sources)
    {
        var list = new List<Found>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var dir in AnyDeskDirs().Distinct())
        {
            var conf = Path.Combine(dir, "user.conf");
            if (!File.Exists(conf)) continue;

            var dates = ReadTraceDates(dir);
            int before = list.Count;
            try
            {
                foreach (var line in File.ReadLines(conf))
                {
                    if (!line.StartsWith("ad.roster.items=", StringComparison.Ordinal)) continue;
                    foreach (var item in line["ad.roster.items=".Length..].Split(';'))
                    {
                        var f = item.Split(',');
                        var id = IdFormat.Normalize(f[0]);
                        if (id.Length == 0 || !IdFormat.IsValid(id) || IdFormat.IsAddress(id) || !seen.Add(id)) continue;
                        // 3º campo: apelido dado no AnyDesk, quando existe.
                        var name = f.Length > 2 ? DecodeAnyDeskText(f[2]) : "";
                        list.Add(new Found(RemoteApp.AnyDesk, id, name, null,
                            dates.TryGetValue(id, out var d) ? d : null, list.Count));
                    }
                }
            }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
            if (list.Count > before) sources.Add(conf);
        }
        return list;
    }

    private static string DecodeAnyDeskText(string s)
    {
        s = s.Trim();
        if (s.Length == 0) return "";
        try { return Uri.UnescapeDataString(s).Trim(); }
        catch (UriFormatException) { return s; }
    }

    /// <summary>Data da última conexão de saída de cada ID, segundo os logs do AnyDesk.</summary>
    private static Dictionary<string, DateTime> ReadTraceDates(string dir)
    {
        var dates = new Dictionary<string, DateTime>(StringComparer.OrdinalIgnoreCase);
        foreach (var file in SafeFiles(dir, "*.trace*"))
        {
            try
            {
                // O AnyDesk mantém o log aberto: abre compartilhado para não falhar.
                using var fs = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
                using var reader = new StreamReader(fs, Encoding.UTF8);
                string? line;
                while ((line = reader.ReadLine()) != null)
                {
                    if (line.IndexOf("onnect", StringComparison.Ordinal) < 0) continue;
                    var m = TraceConnect.Match(line);
                    if (!m.Success) continue;
                    if (!DateTime.TryParseExact(m.Groups[1].Value, "yyyy-MM-dd HH:mm:ss",
                            CultureInfo.InvariantCulture, DateTimeStyles.AssumeLocal, out var when)) continue;
                    var id = IdFormat.Normalize(m.Groups[2].Value);
                    if (!dates.TryGetValue(id, out var old) || when > old) dates[id] = when;
                }
            }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
        }
        return dates;
    }

    // ───────────────────────── Importar para o histórico ─────────────────────────

    public sealed record MergeResult(int Added, int Updated);

    /// <summary>
    /// Junta os itens escolhidos ao histórico. Um ID que já existe só ganha o nome (se não tinha),
    /// a aba (se escolhida) e a data mais recente; um app confirmado pelo usuário não é trocado.
    /// </summary>
    public static MergeResult Merge(IList<HistoryEntry> history, IEnumerable<Found> chosen, string? group)
    {
        int added = 0, updated = 0;
        foreach (var f in chosen)
        {
            var entry = history.FirstOrDefault(h => string.Equals(h.RemoteId, f.Id, StringComparison.OrdinalIgnoreCase));
            if (entry == null)
            {
                history.Add(new HistoryEntry
                {
                    RemoteId = f.Id,
                    Name = f.Name,
                    App = f.App,
                    Confirmed = true,
                    Group = group,
                    LastAccess = f.LastSeen ?? default,
                });
                added++;
                continue;
            }

            if (string.IsNullOrWhiteSpace(entry.Name) && f.Name.Length > 0) entry.Name = f.Name;
            if (group != null) entry.Group = group;
            if (!entry.Confirmed) { entry.App = f.App; entry.Confirmed = true; }
            if (f.LastSeen is { } seen && seen > entry.LastAccess) entry.LastAccess = seen;
            updated++;
        }
        return new MergeResult(added, updated);
    }

    // ───────────────────────── util ─────────────────────────

    private static IEnumerable<string> SafeFiles(string dir, string pattern)
    {
        try { return Directory.Exists(dir) ? Directory.GetFiles(dir, pattern) : Array.Empty<string>(); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return Array.Empty<string>(); }
    }

    private static IEnumerable<string> SafeDirs(string dir, string pattern)
    {
        try { return Directory.Exists(dir) ? Directory.GetDirectories(dir, pattern) : Array.Empty<string>(); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return Array.Empty<string>(); }
    }
}
