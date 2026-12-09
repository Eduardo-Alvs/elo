using System.IO;
using AcessoRemoto.Models;

namespace AcessoRemoto.Services;

/// <summary>Aparência personalizada de uma aba: cor, texto (iniciais ou emoji) e imagem (logo do cliente).</summary>
public sealed class GroupLook
{
    /// <summary>Cor em #RRGGBB; vazia = cor automática pelo nome.</summary>
    public string? Color { get; set; }

    /// <summary>Até 2 letras no lugar das iniciais (ex.: "PC").</summary>
    public string? Symbol { get; set; }

    /// <summary>Nome do arquivo em &lt;pasta de dados&gt;/logos.</summary>
    public string? Image { get; set; }

    [System.Text.Json.Serialization.JsonIgnore]
    public bool IsEmpty => string.IsNullOrEmpty(Color) && string.IsNullOrEmpty(Symbol) && string.IsNullOrEmpty(Image);

    public GroupLook Clone() => new() { Color = Color, Symbol = Symbol, Image = Image };
}

public static class GroupLooks
{
    /// <summary>Paleta oferecida no editor (a mesma da cor automática).</summary>
    public static readonly string[] Palette =
    {
        "#7C8CFF", "#34D399", "#F5B85C", "#F87171", "#22B8F0", "#A07CFF", "#F472B6", "#94A3B8",
    };

    public static string LogoFolder => Path.Combine(Storage.Folder, "logos");

    public static GroupLook? Get(AppSettings s, string group) =>
        s.GroupLooks.FirstOrDefault(kv => kv.Key.Equals(group, StringComparison.OrdinalIgnoreCase)).Value;

    public static void Set(AppSettings s, string group, GroupLook? look)
    {
        foreach (var key in s.GroupLooks.Keys.Where(k => k.Equals(group, StringComparison.OrdinalIgnoreCase)).ToList())
            s.GroupLooks.Remove(key);
        if (look is { IsEmpty: false }) s.GroupLooks[group] = look;
    }

    public static void Rename(AppSettings s, string oldName, string newName)
    {
        var look = Get(s, oldName);
        Set(s, oldName, null);
        Set(s, newName, look);
    }

    /// <summary>Cor da aba: a escolhida ou uma automática pelo nome.</summary>
    public static string ColorFor(string group, GroupLook? look) =>
        !string.IsNullOrEmpty(look?.Color) ? look.Color : AutoColor(group);

    public static string AutoColor(string group) =>
        Palette[Math.Abs(group.ToUpperInvariant().Sum(ch => ch)) % 7];

    public static string SymbolFor(string group, GroupLook? look) =>
        string.IsNullOrWhiteSpace(look?.Symbol) ? Initials(group) : look.Symbol.Trim();

    /// <summary>Caminho completo da imagem, se existir.</summary>
    public static string? ImagePath(GroupLook? look)
    {
        if (string.IsNullOrEmpty(look?.Image)) return null;
        var path = Path.Combine(LogoFolder, Path.GetFileName(look.Image));
        return File.Exists(path) ? path : null;
    }

    public static string NewImageName() => $"{Guid.NewGuid():N}.png";

    /// <summary>Apaga imagens que nenhuma aba usa mais (trocadas ou removidas).</summary>
    public static void CleanUnused(AppSettings s)
    {
        try
        {
            if (!Directory.Exists(LogoFolder)) return;
            var used = s.GroupLooks.Values.Select(l => l.Image).Where(i => i != null).ToHashSet(StringComparer.OrdinalIgnoreCase);
            foreach (var file in Directory.GetFiles(LogoFolder, "*.png"))
                if (!used.Contains(Path.GetFileName(file))) File.Delete(file);
        }
        catch { /* não é importante */ }
    }

    public static string Initials(string name)
    {
        var words = name.Split(new[] { ' ', '-', '_', '.' }, StringSplitOptions.RemoveEmptyEntries)
                        .Where(w => char.IsLetterOrDigit(w[0])).ToList();
        if (words.Count == 0) return "?";
        return words.Count == 1
            ? words[0][..Math.Min(2, words[0].Length)].ToUpperInvariant()
            : $"{char.ToUpperInvariant(words[0][0])}{char.ToUpperInvariant(words[1][0])}";
    }

    /// <summary>Até 2 "letras" visíveis (um emoji conta como uma).</summary>
    public static string ClampSymbol(string text)
    {
        var e = System.Globalization.StringInfo.GetTextElementEnumerator(text.Trim());
        var sb = new System.Text.StringBuilder();
        int n = 0;
        while (n < 2 && e.MoveNext()) { sb.Append(e.GetTextElement()); n++; }
        return sb.ToString();
    }
}
