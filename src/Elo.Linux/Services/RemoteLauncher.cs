using System.Diagnostics;
using AcessoRemoto.Models;

namespace AcessoRemoto.Services;

/// <summary>Abre as sessões no Linux: AnyDesk, RustDesk (também Flatpak), TeamViewer e RDP (Remmina ou FreeRDP).</summary>
public static class RemoteLauncher
{
    private static readonly string Home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);

    private static readonly Dictionary<RemoteApp, string[]> Candidates = new()
    {
        [RemoteApp.AnyDesk] = new[] { "anydesk", "/usr/bin/anydesk", "/opt/anydesk/anydesk",
                                      "/var/lib/flatpak/exports/bin/com.anydesk.Anydesk",
                                      $"{Home}/.local/share/flatpak/exports/bin/com.anydesk.Anydesk" },
        [RemoteApp.RustDesk] = new[] { "rustdesk", "/usr/bin/rustdesk", "/usr/lib/rustdesk/rustdesk", "/usr/share/rustdesk/rustdesk",
                                       "/var/lib/flatpak/exports/bin/com.rustdesk.RustDesk",
                                       $"{Home}/.local/share/flatpak/exports/bin/com.rustdesk.RustDesk" },
        [RemoteApp.TeamViewer] = new[] { "teamviewer", "/usr/bin/teamviewer", "/opt/teamviewer/tv_bin/script/teamviewer" },
        [RemoteApp.RDP] = new[] { "remmina", "/var/lib/flatpak/exports/bin/org.remmina.Remmina",
                                  $"{Home}/.local/share/flatpak/exports/bin/org.remmina.Remmina",
                                  "sdl-freerdp3", "sdl-freerdp", "xfreerdp3", "xfreerdp", "wlfreerdp" },
    };

    /// <summary>Cliente RDP encontrado (Remmina de preferência); "remmina" se não houver nenhum.</summary>
    public static string RdpPath => Detect(RemoteApp.RDP) ?? "remmina";

    public static string? Detect(RemoteApp app)
    {
        foreach (var candidate in Candidates[app])
        {
            var path = candidate.Contains('/') ? candidate : Which(candidate);
            if (path != null && File.Exists(path)) return path;
        }
        return null;
    }

    private static string? Which(string name)
    {
        foreach (var dir in (Environment.GetEnvironmentVariable("PATH") ?? "/usr/local/bin:/usr/bin:/bin").Split(':'))
        {
            if (dir.Length == 0) continue;
            var full = Path.Combine(dir, name);
            if (File.Exists(full)) return full;
        }
        return null;
    }

    public static void Launch(RemoteApp app, string exe, string id, string? password)
    {
        var psi = new ProcessStartInfo(exe) { UseShellExecute = false };
        bool sendPassword = false;
        switch (app)
        {
            case RemoteApp.AnyDesk:
                psi.ArgumentList.Add(id);
                if (password != null)
                {
                    psi.ArgumentList.Add("--with-password");
                    psi.RedirectStandardInput = sendPassword = true;
                }
                break;

            case RemoteApp.RustDesk:
                psi.ArgumentList.Add("--connect");
                psi.ArgumentList.Add(id);
                if (password != null) { psi.ArgumentList.Add("--password"); psi.ArgumentList.Add(password); }
                break;

            case RemoteApp.TeamViewer:
                // O TeamViewer para Linux não documenta conexão por linha de comando: o ID também vai
                // para a área de transferência (ver MainWindow), para colar se ele não conectar sozinho.
                psi.ArgumentList.Add("-i");
                psi.ArgumentList.Add(id);
                if (password != null) { psi.ArgumentList.Add("--Password"); psi.ArgumentList.Add(password); }
                break;

            default:
                var name = Path.GetFileName(exe).ToLowerInvariant();
                if (name.Contains("remmina"))
                {
                    psi.ArgumentList.Add("-c");
                    psi.ArgumentList.Add("rdp://" + id);
                }
                else
                {
                    psi.ArgumentList.Add("/v:" + id);
                    psi.ArgumentList.Add("/dynamic-resolution");
                    psi.ArgumentList.Add("+clipboard");
                    psi.ArgumentList.Add("/cert:tofu");
                }
                break;
        }

        var process = Process.Start(psi) ?? throw new InvalidOperationException("o processo não iniciou");
        if (sendPassword)
        {
            process.StandardInput.WriteLine(password);
            process.StandardInput.Close();
        }
    }

    /// <summary>Abre arquivo, pasta ou link no aplicativo padrão (xdg-open).</summary>
    public static void Open(string target)
    {
        var psi = new ProcessStartInfo("xdg-open") { UseShellExecute = false };
        psi.ArgumentList.Add(target);
        Process.Start(psi);
    }
}
