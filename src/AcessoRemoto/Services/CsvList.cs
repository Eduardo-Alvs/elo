using System.Globalization;
using System.IO;
using System.Text;
using AcessoRemoto.Models;

namespace AcessoRemoto.Services;

/// <summary>
/// Lista de acessos em CSV, no formato que o Excel brasileiro abre direto:
///   aba;filial;nome;id;aplicativo;anydesk;rustdesk;teamviewer;rdp
/// Cada linha precisa de um ID: na coluna id (com o aplicativo ao lado) ou numa coluna de aplicativo.
/// Uma máquina com AnyDesk e RustDesk vai numa linha só, com os dois IDs.
/// Na importação também aceita colunas de senha ("senha anydesk", "senha rustdesk"… ou só "senha");
/// a exportação em CSV nunca grava senhas.
/// Aceita ';' ou ',' como separador e campos entre aspas.
/// </summary>
public static class CsvList
{
    public const string Header = "aba;filial;nome;id;aplicativo;anydesk;rustdesk;teamviewer;rdp";

    /// <summary>Uma linha: o ID principal (Id/App) e todos os IDs por aplicativo (Ids, já com o principal).</summary>
    public sealed record Row(int Line, string? Group, string Name, string Id, RemoteApp? App,
                             IReadOnlyDictionary<RemoteApp, string> Ids)
    {
        /// <summary>Filial dentro da aba (coluna "filial").</summary>
        public string? Branch { get; init; }

        /// <summary>Senhas em texto, por aplicativo (só na importação).</summary>
        public IReadOnlyDictionary<RemoteApp, string> Passwords { get; init; } = new Dictionary<RemoteApp, string>();
    }

    public sealed record ParseResult(List<Row> Rows, List<string> Errors);

    public static string Template() => string.Join("\r\n",
        Header,
        "Padaria Central;Centro;Caixa 1;123456789;AnyDesk;;;;",
        "Padaria Central;Centro;Caixa 2;;;223344556;987654321;;",
        "Padaria Central;Bairro Alto;Caixa 1;;;334455667;876543210;;",
        "Clínica Bem Estar;;Recepção;1405228931;TeamViewer;;;;",
        "Clínica Bem Estar;;Servidor;192.168.0.50;RDP;;;;",
        ";;Cliente sem aba;555666777;;;;;") + "\r\n";

    public static string Export(IEnumerable<HistoryEntry> entries)
    {
        var sb = new StringBuilder(Header).Append("\r\n");
        foreach (var e in entries)
        {
            var cols = new List<string> { Quote(e.Group ?? ""), Quote(e.Group != null ? e.Branch ?? "" : ""), Quote(e.Name), Quote(e.RemoteId), e.AppName };
            // As colunas por aplicativo só são preenchidas quando o perfil tem mais de um ID.
            cols.AddRange(PerApp.Select(a => e.IsMulti ? Quote(e.IdFor(a) ?? "") : ""));
            sb.Append(string.Join(";", cols)).Append("\r\n");
        }
        return sb.ToString();
    }

    /// <summary>Grava com BOM UTF-8 para o Excel mostrar os acentos corretamente.</summary>
    public static void Save(string file, string content) =>
        File.WriteAllText(file, content, new UTF8Encoding(encoderShouldEmitUTF8Identifier: true));

    public static string Load(string file)
    {
        var bytes = File.ReadAllBytes(file);
        try
        {
            return new UTF8Encoding(false, throwOnInvalidBytes: true).GetString(bytes).TrimStart('﻿');
        }
        catch (DecoderFallbackException)
        {
            // Planilha salva como "CSV (separado por vírgulas)" antigo: Windows-1252.
            return CodePagesEncoding().GetString(bytes);
        }
    }

    private static Encoding CodePagesEncoding()
    {
        Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
        return Encoding.GetEncoding(1252);
    }

    public static ParseResult Parse(string text)
    {
        var rows = new List<Row>();
        var errors = new List<string>();
        var lines = text.Replace("\r\n", "\n").Replace('\r', '\n').Split('\n');

        int first = Array.FindIndex(lines, l => l.Trim().Length > 0);
        if (first < 0) return new ParseResult(rows, errors);

        char sep = lines[first].Count(c => c == ';') >= lines[first].Count(c => c == ',') ? ';' : ',';

        // Colunas: pelo cabeçalho, se houver; senão a ordem padrão aba;nome;id;aplicativo.
        // Sem cabeçalho: a ordem antiga aba;nome;id;aplicativo (a filial só é lida pelo cabeçalho).
        int cGroup = 0, cName = 1, cId = 2, cApp = 3, cBranch = -1;
        var cPerApp = PerApp.ToDictionary(a => a, a => 4 + Array.IndexOf(PerApp, a));
        var cPass = PerApp.ToDictionary(a => a, _ => -1);
        int cPassMain = -1;
        var head = Split(lines[first], sep).Select(Key).ToList();
        bool hasHeader = head.Any(h => h is "id" or "endereco" or "ip" or "codigo")
                         || head.Any(h => ParseApp(h) != null);
        if (hasHeader)
        {
            cGroup = head.FindIndex(h => h is "aba" or "grupo" or "cliente" or "empresa");
            cName = head.FindIndex(h => h is "nome" or "maquina" or "computador" or "descricao");
            cId = head.FindIndex(h => h is "id" or "endereco" or "ip" or "codigo");
            cApp = head.FindIndex(h => h is "aplicativo" or "app" or "programa" or "software");
            cBranch = head.FindIndex(h => h is "filial" or "subaba" or "unidade" or "loja");
            foreach (var a in PerApp)
            {
                cPerApp[a] = head.FindIndex(h => h.Length > 0 && ParseApp(h) == a);
                cPass[a] = head.FindIndex(h => h.StartsWith("senha") && h.Length > 5 && ParseApp(h[5..]) == a);
            }
            cPassMain = head.FindIndex(h => h is "senha" or "password");
        }

        for (int i = hasHeader ? first + 1 : first; i < lines.Length; i++)
        {
            if (lines[i].Trim().Length == 0) continue;
            int lineNo = i + 1;
            var f = Split(lines[i], sep);
            string Get(int c) => c >= 0 && c < f.Count ? f[c].Trim() : "";

            RemoteApp? app = null;
            var rawApp = Get(cApp);
            if (rawApp.Length > 0)
            {
                app = ParseApp(rawApp);
                if (app == null) { errors.Add($"Linha {lineNo}: aplicativo desconhecido \"{rawApp}\"."); continue; }
            }

            var ids = new Dictionary<RemoteApp, string>();
            string? bad = null;
            foreach (var a in PerApp)
            {
                var raw = Get(cPerApp[a]);
                var v = IdFormat.Normalize(raw);
                if (v.Length == 0) continue;
                if (!IdFormat.IsValid(v)) { bad = $"Linha {lineNo}: ID do {a} inválido \"{raw}\"."; break; }
                ids[a] = v;
            }
            if (bad != null) { errors.Add(bad); continue; }

            var id = IdFormat.Normalize(Get(cId));
            if (id.Length > 0 && !IdFormat.IsValid(id)) { errors.Add($"Linha {lineNo}: ID inválido \"{Get(cId)}\"."); continue; }
            if (id.Length == 0)
            {
                if (ids.Count == 0) { errors.Add($"Linha {lineNo}: sem ID."); continue; }
                // Sem a coluna id: o principal é o primeiro aplicativo preenchido.
                var firstApp = PerApp.First(ids.ContainsKey);
                id = ids[firstApp];
                app ??= firstApp;
            }
            else if (app is { } known) ids[known] = id;
            else if (app == null && ids.FirstOrDefault(kv => kv.Value.Equals(id, StringComparison.OrdinalIgnoreCase)) is { Value: not null } same)
                app = same.Key;

            var passwords = new Dictionary<RemoteApp, string>();
            foreach (var a in PerApp)
                if (Get(cPass[a]) is { Length: > 0 } pw && ids.ContainsKey(a)) passwords[a] = pw;
            if (Get(cPassMain) is { Length: > 0 } main && app is { } mainApp && !passwords.ContainsKey(mainApp))
                passwords[mainApp] = main;

            var group = Get(cGroup);
            var branch = Get(cBranch);
            rows.Add(new Row(lineNo, group.Length == 0 ? null : group, Get(cName), id, app, ids)
            {
                Passwords = passwords,
                Branch = group.Length > 0 && branch.Length > 0 ? branch : null,
            });
        }

        return new ParseResult(rows, errors);
    }

    /// <summary>
    /// Junta as linhas ao histórico. Uma máquina já cadastrada (por qualquer um dos IDs) ganha o nome,
    /// a aba e os IDs da linha; as novas entram no fim.
    /// </summary>
    public static (int Added, int Updated) Merge(IList<HistoryEntry> history, IEnumerable<Row> rows,
                                                 Func<string, string> ensureGroup, RemoteApp fallbackApp,
                                                 Func<string, string, string>? ensureBranch = null)
    {
        int added = 0, updated = 0;
        foreach (var row in rows)
        {
            var group = row.Group != null ? ensureGroup(row.Group) : null;
            var branch = group != null && row.Branch != null ? ensureBranch?.Invoke(group, row.Branch) ?? row.Branch : null;
            var keys = row.Ids.Values.Append(row.Id).ToList();
            var entry = history.FirstOrDefault(h => keys.Any(h.HasId));
            if (entry == null)
            {
                entry = new HistoryEntry { Name = row.Name, Group = group, Branch = branch };
                if (row.Ids.Count > 0) entry.SetIds(new Dictionary<RemoteApp, string>(row.Ids), row.App);
                else
                {
                    entry.RemoteId = row.Id;
                    entry.App = row.App ?? (IdFormat.IsAddress(row.Id) ? RemoteApp.RDP : fallbackApp);
                }
                entry.Confirmed = row.App != null || row.Ids.Count > 0;
                foreach (var kv in row.Passwords) entry.SetPassword(kv.Key, kv.Value);
                history.Add(entry);
                added++;
                continue;
            }

            if (row.Name.Length > 0) entry.Name = row.Name;
            if (group != null)
            {
                entry.Group = group;
                entry.Branch = branch; // a linha define a filial (vazia = sem filial)
            }
            if (row.Ids.Count > 1 || (row.Ids.Count == 1 && entry.IsMulti))
            {
                var merged = new Dictionary<RemoteApp, string>(entry.Ids);
                foreach (var kv in row.Ids) merged[kv.Key] = kv.Value;
                entry.SetIds(merged);
                entry.Confirmed = true;
            }
            else if (row.App is { } app && app != entry.App) { entry.App = app; entry.Confirmed = true; }
            foreach (var kv in row.Passwords.Where(kv => entry.Ids.ContainsKey(kv.Key))) entry.SetPassword(kv.Key, kv.Value);
            updated++;
        }
        return (added, updated);
    }

    /// <summary>Ordem das colunas por aplicativo.</summary>
    private static readonly RemoteApp[] PerApp = { RemoteApp.AnyDesk, RemoteApp.RustDesk, RemoteApp.TeamViewer, RemoteApp.RDP };

    public static RemoteApp? ParseApp(string raw) => Key(raw) switch
    {
        "anydesk" or "any" or "ad" => RemoteApp.AnyDesk,
        "rustdesk" or "rust" or "rd" => RemoteApp.RustDesk,
        "teamviewer" or "team" or "tv" => RemoteApp.TeamViewer,
        "rdp" or "mstsc" or "areadetrabalhoremota" or "remota" or "terminalservice" => RemoteApp.RDP,
        _ => null,
    };

    /// <summary>Minúsculas, sem acentos, espaços ou pontuação: "Área de Trabalho" → "areadetrabalho".</summary>
    private static string Key(string s)
    {
        var sb = new StringBuilder();
        foreach (var c in s.Normalize(NormalizationForm.FormD))
            if (CharUnicodeInfo.GetUnicodeCategory(c) != UnicodeCategory.NonSpacingMark && char.IsLetterOrDigit(c))
                sb.Append(char.ToLowerInvariant(c));
        return sb.ToString();
    }

    private static List<string> Split(string line, char sep)
    {
        var fields = new List<string>();
        var sb = new StringBuilder();
        bool quoted = false;
        for (int i = 0; i < line.Length; i++)
        {
            char c = line[i];
            if (quoted)
            {
                if (c == '"' && i + 1 < line.Length && line[i + 1] == '"') { sb.Append('"'); i++; }
                else if (c == '"') quoted = false;
                else sb.Append(c);
            }
            else if (c == '"') quoted = true;
            else if (c == sep) { fields.Add(sb.ToString()); sb.Clear(); }
            else sb.Append(c);
        }
        fields.Add(sb.ToString());
        return fields;
    }

    private static string Quote(string s) =>
        s.IndexOfAny(new[] { ';', ',', '"', '\n' }) >= 0 ? "\"" + s.Replace("\"", "\"\"") + "\"" : s;
}
