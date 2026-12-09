using System.Globalization;
using System.IO;
using System.Text;
using AcessoRemoto.Models;

namespace AcessoRemoto.Services;

/// <summary>
/// Lista de acessos em CSV, no formato que o Excel brasileiro abre direto:
///   aba;nome;id;aplicativo
/// Só o id é obrigatório. Aceita ';' ou ',' como separador e campos entre aspas.
/// </summary>
public static class CsvList
{
    public const string Header = "aba;nome;id;aplicativo";

    public sealed record Row(int Line, string? Group, string Name, string Id, RemoteApp? App);

    public sealed record ParseResult(List<Row> Rows, List<string> Errors);

    public static string Template() => string.Join("\r\n",
        Header,
        "Padaria Central;Caixa 1;123456789;AnyDesk",
        "Padaria Central;Escritório;987654321;RustDesk",
        "Clínica Bem Estar;Recepção;1405228931;TeamViewer",
        "Clínica Bem Estar;Servidor;192.168.0.50;RDP",
        ";Cliente sem aba;555666777;") + "\r\n";

    public static string Export(IEnumerable<HistoryEntry> entries)
    {
        var sb = new StringBuilder(Header).Append("\r\n");
        foreach (var e in entries)
            sb.Append(string.Join(";", Quote(e.Group ?? ""), Quote(e.Name), Quote(e.RemoteId), e.AppName)).Append("\r\n");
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
        int cGroup = 0, cName = 1, cId = 2, cApp = 3;
        var head = Split(lines[first], sep).Select(Key).ToList();
        bool hasHeader = head.Any(h => h is "id" or "endereco" or "ip" or "codigo");
        if (hasHeader)
        {
            cGroup = head.FindIndex(h => h is "aba" or "grupo" or "cliente" or "empresa");
            cName = head.FindIndex(h => h is "nome" or "maquina" or "computador" or "descricao");
            cId = head.FindIndex(h => h is "id" or "endereco" or "ip" or "codigo");
            cApp = head.FindIndex(h => h is "aplicativo" or "app" or "programa" or "software");
        }

        for (int i = hasHeader ? first + 1 : first; i < lines.Length; i++)
        {
            if (lines[i].Trim().Length == 0) continue;
            int lineNo = i + 1;
            var f = Split(lines[i], sep);
            string Get(int c) => c >= 0 && c < f.Count ? f[c].Trim() : "";

            var id = IdFormat.Normalize(Get(cId));
            if (id.Length == 0) { errors.Add($"Linha {lineNo}: sem ID."); continue; }
            if (!IdFormat.IsValid(id)) { errors.Add($"Linha {lineNo}: ID inválido \"{Get(cId)}\"."); continue; }

            RemoteApp? app = null;
            var rawApp = Get(cApp);
            if (rawApp.Length > 0)
            {
                app = ParseApp(rawApp);
                if (app == null) { errors.Add($"Linha {lineNo}: aplicativo desconhecido \"{rawApp}\"."); continue; }
            }

            var group = Get(cGroup);
            rows.Add(new Row(lineNo, group.Length == 0 ? null : group, Get(cName), id, app));
        }

        return new ParseResult(rows, errors);
    }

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
