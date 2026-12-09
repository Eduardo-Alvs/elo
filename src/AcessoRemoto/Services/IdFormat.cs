using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace AcessoRemoto.Services;

public static class IdFormat
{
    private static readonly Regex Allowed = new(@"^[A-Za-z0-9@._:\-]{3,253}$", RegexOptions.Compiled);
    private static readonly Regex Ipv4 = new(@"^\d{1,3}(\.\d{1,3}){3}(:\d{1,5})?$", RegexOptions.Compiled);
    private static readonly Regex HostName = new(@"^(?=.*[A-Za-z])[A-Za-z0-9\-]+(\.[A-Za-z0-9\-]+)+(:\d{1,5})?$", RegexOptions.Compiled);

    /// <summary>IP (com porta opcional) ou nome de rede com ponto (ex.: servidor.empresa.local): alvo de RDP.</summary>
    public static bool IsAddress(string? id) =>
        !string.IsNullOrEmpty(id) && !id.Contains('@') &&
        (Ipv4.IsMatch(id) || HostName.IsMatch(id) || id.Equals("localhost", StringComparison.OrdinalIgnoreCase));

    /// <summary>Remove espaços (e traços, se o resto for numérico) do texto colado.</summary>
    public static string Normalize(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw)) return "";
        var noSpace = new string(raw.Where(c => !char.IsWhiteSpace(c)).ToArray());
        var noDash = noSpace.Replace("-", "");
        return noDash.Length > 0 && noDash.All(char.IsDigit) ? noDash : noSpace;
    }

    public static bool IsValid(string id) => Allowed.IsMatch(id);

    /// <summary>Texto da área de transferência que parece um ID numérico de AnyDesk/RustDesk.</summary>
    public static bool LooksLikeId(string? text)
    {
        if (string.IsNullOrWhiteSpace(text) || text.Length > 40) return false;
        var n = Normalize(text);
        return n.Length is >= 8 and <= 12 && n.All(char.IsDigit);
    }

    /// <summary>Agrupa IDs numéricos de 3 em 3 a partir da direita: 1 234 567 890.</summary>
    public static string Pretty(string id)
    {
        if (id.Length < 6 || !id.All(char.IsDigit)) return id;
        var sb = new StringBuilder();
        int first = id.Length % 3;
        for (int i = 0; i < id.Length; i++)
        {
            if (i > 0 && (i - first) % 3 == 0) sb.Append(' ');
            sb.Append(id[i]);
        }
        return sb.ToString();
    }

    public static string Relative(DateTime when)
    {
        var now = DateTime.Now;
        var diff = now - when;
        var pt = CultureInfo.GetCultureInfo("pt-BR");
        if (diff.TotalSeconds < 60) return "agora";
        if (diff.TotalMinutes < 60) return $"há {(int)diff.TotalMinutes} min";
        if (when.Date == now.Date) return $"hoje, {when:HH:mm}";
        if (when.Date == now.Date.AddDays(-1)) return $"ontem, {when:HH:mm}";
        if (diff.TotalDays < 7) return when.ToString("dddd, HH:mm", pt);
        return when.ToString("dd/MM/yyyy HH:mm", pt);
    }
}
