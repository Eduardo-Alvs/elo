using System.IO;
using System.IO.Compression;
using System.Text;
using System.Text.Json;
using AcessoRemoto.Models;

namespace AcessoRemoto.Services;

/// <summary>
/// Pacote para compartilhar abas com outra pessoa: um .elo é um zip com
///   lista.csv   a mesma planilha do "Exportar lista" (abre no Excel se extrair)
///   abas.json   ordem das abas e a aparência de cada uma (cor, letras, logo)
///   logos/      as imagens das abas
///   senhas.bin  (opcional) senhas dos IDs, criptografadas com a senha do pacote (PBKDF2 + AES-GCM)
/// Sem senha do pacote, as senhas não entram.
/// </summary>
public static class EloPackage
{
    public const string Extension = ".elo";

    public sealed class TabInfo
    {
        public string Nome { get; set; } = "";
        public string? Cor { get; set; }
        public string? Letras { get; set; }
        /// <summary>Caminho dentro do pacote (logos/…png).</summary>
        public string? Imagem { get; set; }
        /// <summary>Filiais da aba, na ordem.</summary>
        public List<string>? Filiais { get; set; }
    }

    public sealed class Manifest
    {
        public int Versao { get; set; } = 1;
        public List<TabInfo> Abas { get; set; } = new();
        /// <summary>Sal do PBKDF2 (base64), se o pacote tiver senhas.</summary>
        public string? SenhasSal { get; set; }
    }

    public sealed class SavedPassword
    {
        public RemoteApp App { get; set; }
        public string Id { get; set; } = "";
        public string Senha { get; set; } = "";
    }

    public sealed record Content(string Csv, List<TabInfo> Tabs, Dictionary<string, byte[]> Images,
                                 byte[]? PasswordSalt, byte[]? EncryptedPasswords)
    {
        public bool HasPasswords => PasswordSalt != null && EncryptedPasswords != null;

        /// <summary>Abre as senhas. Lança CryptographicException se a senha do pacote estiver errada.</summary>
        public List<SavedPassword> UnlockPasswords(string packagePassword)
        {
            if (!HasPasswords) return new();
            var json = Secrets.Decrypt(Secrets.PackageKey(packagePassword, PasswordSalt!), EncryptedPasswords!);
            return JsonSerializer.Deserialize<List<SavedPassword>>(json, Json) ?? new();
        }
    }

    /// <summary>Quantas senhas as entradas têm (para perguntar se entram no pacote).</summary>
    public static int CountPasswords(IEnumerable<HistoryEntry> entries) => entries.Sum(e => e.Passwords.Count);

    /// <summary>Grava as senhas abertas no histórico, nos perfis com o mesmo ID. Devolve quantas.</summary>
    public static int ApplyPasswords(IEnumerable<HistoryEntry> history, IEnumerable<SavedPassword> passwords)
    {
        int n = 0;
        var list = history.ToList();
        foreach (var p in passwords.Where(p => p.Senha.Length > 0))
            foreach (var h in list.Where(h => h.IdFor(p.App) is { } id && id.Equals(p.Id, StringComparison.OrdinalIgnoreCase)))
            {
                h.SetPassword(p.App, p.Senha);
                n++;
            }
        return n;
    }

    private static readonly JsonSerializerOptions Json = new()
    {
        WriteIndented = true,
        Converters = { new System.Text.Json.Serialization.JsonStringEnumConverter() },
    };

    public static bool IsPackage(string file) =>
        Path.GetExtension(file).Equals(Extension, StringComparison.OrdinalIgnoreCase);

    /// <summary>Grava as entradas e a aparência das abas que elas usam (ou das abas indicadas).</summary>
    public static void Save(string file, IReadOnlyCollection<HistoryEntry> entries, AppSettings settings,
                            IEnumerable<string>? groups = null, string? packagePassword = null)
    {
        var tabs = (groups ?? settings.Groups.Where(g => entries.Any(e => string.Equals(e.Group, g, StringComparison.OrdinalIgnoreCase))))
                   .Distinct(StringComparer.OrdinalIgnoreCase).ToList();

        var tmp = file + ".tmp";
        using (var zip = ZipFile.Open(tmp, ZipArchiveMode.Create))
        {
            var manifest = new Manifest();
            foreach (var g in tabs)
            {
                var look = GroupLooks.Get(settings, g);
                var branches = BranchList.Get(settings, g);
                var info = new TabInfo { Nome = g, Cor = look?.Color, Letras = look?.Symbol,
                                         Filiais = branches.Count > 0 ? branches.ToList() : null };
                if (GroupLooks.ImagePath(look) is { } img)
                {
                    info.Imagem = $"logos/{Path.GetFileName(img)}";
                    zip.CreateEntryFromFile(img, info.Imagem, CompressionLevel.Optimal);
                }
                manifest.Abas.Add(info);
            }

            if (!string.IsNullOrEmpty(packagePassword))
            {
                var saved = entries.SelectMany(e => e.Ids.Select(kv => new SavedPassword
                                   { App = kv.Key, Id = kv.Value, Senha = e.PasswordFor(kv.Key) ?? "" }))
                                   .Where(p => p.Senha.Length > 0).ToList();
                if (saved.Count > 0)
                {
                    var salt = System.Security.Cryptography.RandomNumberGenerator.GetBytes(16);
                    manifest.SenhasSal = Convert.ToBase64String(salt);
                    var data = Secrets.Encrypt(Secrets.PackageKey(packagePassword, salt), JsonSerializer.SerializeToUtf8Bytes(saved, Json));
                    using var s = zip.CreateEntry("senhas.bin", CompressionLevel.NoCompression).Open();
                    s.Write(data);
                }
            }

            Write(zip, "abas.json", JsonSerializer.Serialize(manifest, Json));
            Write(zip, "lista.csv", "﻿" + CsvList.Export(entries));
        }
        File.Move(tmp, file, overwrite: true);
    }

    public static Content Load(string file)
    {
        using var zip = ZipFile.OpenRead(file);
        var csvEntry = zip.GetEntry("lista.csv") ?? throw new InvalidDataException("O pacote não tem a lista (lista.csv).");
        string csv;
        using (var r = new StreamReader(csvEntry.Open(), Encoding.UTF8)) csv = r.ReadToEnd().TrimStart('﻿');

        var manifest = new Manifest();
        var images = new Dictionary<string, byte[]>(StringComparer.OrdinalIgnoreCase);
        if (zip.GetEntry("abas.json") is { } m)
        {
            using var r = new StreamReader(m.Open(), Encoding.UTF8);
            manifest = JsonSerializer.Deserialize<Manifest>(r.ReadToEnd(), Json) ?? new();
        }
        var tabs = manifest.Abas;

        byte[]? salt = null, secrets = null;
        if (manifest.SenhasSal != null && zip.GetEntry("senhas.bin") is { Length: < 10_000_000 } sb)
        {
            salt = Convert.FromBase64String(manifest.SenhasSal);
            using var ms = new MemoryStream();
            using (var st = sb.Open()) st.CopyTo(ms);
            secrets = ms.ToArray();
        }
        foreach (var t in tabs.Where(t => !string.IsNullOrEmpty(t.Imagem)))
        {
            if (zip.GetEntry(t.Imagem!) is not { } e || e.Length > 5_000_000) { t.Imagem = null; continue; }
            using var ms = new MemoryStream();
            using (var s = e.Open()) s.CopyTo(ms);
            images[t.Imagem!] = ms.ToArray();
        }
        return new Content(csv, tabs, images, salt, secrets);
    }

    /// <summary>
    /// Cria as abas do pacote, na ordem dele, e aplica a aparência. Uma aba que já existe só ganha
    /// o que não tinha (logo, cor, letras): a personalização de quem importa é mantida.
    /// </summary>
    public static int ApplyTabs(AppSettings settings, Content content, Func<string, string> ensureGroup)
    {
        int looks = 0;
        foreach (var t in content.Tabs.Where(t => t.Nome.Trim().Length > 0))
        {
            var group = ensureGroup(t.Nome.Trim());
            foreach (var b in t.Filiais ?? new()) if (b.Trim().Length > 0) BranchList.Ensure(settings, group, b);
            var look = GroupLooks.Get(settings, group)?.Clone() ?? new GroupLook();
            bool changed = false;

            if (string.IsNullOrEmpty(look.Image) || GroupLooks.ImagePath(look) == null)
            {
                if (t.Imagem != null && content.Images.TryGetValue(t.Imagem, out var bytes))
                {
                    Directory.CreateDirectory(GroupLooks.LogoFolder);
                    var name = GroupLooks.NewImageName();
                    File.WriteAllBytes(Path.Combine(GroupLooks.LogoFolder, name), bytes);
                    look.Image = name;
                    changed = true;
                }
            }
            if (string.IsNullOrEmpty(look.Color) && !string.IsNullOrEmpty(t.Cor)) { look.Color = t.Cor; changed = true; }
            if (string.IsNullOrEmpty(look.Symbol) && !string.IsNullOrEmpty(t.Letras))
            {
                look.Symbol = GroupLooks.ClampSymbol(t.Letras);
                changed = true;
            }

            if (changed) { GroupLooks.Set(settings, group, look); looks++; }
        }
        return looks;
    }

    private static void Write(ZipArchive zip, string name, string text)
    {
        using var w = new StreamWriter(zip.CreateEntry(name, CompressionLevel.Optimal).Open(), new UTF8Encoding(false));
        w.Write(text);
    }
}
