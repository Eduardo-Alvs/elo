using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using AcessoRemoto.Models;

namespace AcessoRemoto.Services;

public static class RemoteLauncher
{
    /// <summary>Cliente de Área de Trabalho Remota que acompanha o Windows.</summary>
    public static string RdpPath => Path.Combine(Environment.SystemDirectory, "mstsc.exe");

    /// <summary>Procura o executável nas pastas de instalação, em processos abertos e em Downloads (versão portátil).</summary>
    public static string? Detect(RemoteApp app)
    {
        string pf = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles);
        string pf86 = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86);
        string local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        string downloads = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Downloads");

        if (app == RemoteApp.RDP) return File.Exists(RdpPath) ? RdpPath : null;

        string[] candidates = app switch
        {
            RemoteApp.AnyDesk => new[]
            {
                Path.Combine(pf86, "AnyDesk", "AnyDesk.exe"),
                Path.Combine(pf, "AnyDesk", "AnyDesk.exe"),
                Path.Combine(local, "AnyDesk", "AnyDesk.exe"),
            },
            RemoteApp.RustDesk => new[]
            {
                Path.Combine(pf, "RustDesk", "rustdesk.exe"),
                Path.Combine(pf86, "RustDesk", "rustdesk.exe"),
                Path.Combine(local, "RustDesk", "rustdesk.exe"),
                Path.Combine(local, "Programs", "RustDesk", "rustdesk.exe"),
            },
            _ => new[]
            {
                Path.Combine(pf, "TeamViewer", "TeamViewer.exe"),
                Path.Combine(pf86, "TeamViewer", "TeamViewer.exe"),
            },
        };

        foreach (var c in candidates)
            if (File.Exists(c)) return c;

        var processName = app switch
        {
            RemoteApp.AnyDesk => "AnyDesk",
            RemoteApp.RustDesk => "rustdesk",
            _ => "TeamViewer",
        };
        foreach (var p in Process.GetProcessesByName(processName))
        {
            try
            {
                var file = p.MainModule?.FileName;
                if (file != null && File.Exists(file)) return file;
            }
            catch { /* processo de serviço/sistema: sem acesso */ }
            finally { p.Dispose(); }
        }

        // Versão portátil baixada (o download do TeamViewer é um instalador, por isso fica de fora).
        if (app == RemoteApp.TeamViewer) return null;
        try
        {
            if (Directory.Exists(downloads))
            {
                var pattern = app == RemoteApp.AnyDesk ? "AnyDesk*.exe" : "rustdesk*.exe";
                return new DirectoryInfo(downloads).GetFiles(pattern)
                    .OrderByDescending(f => f.LastWriteTime)
                    .FirstOrDefault()?.FullName;
            }
        }
        catch { }

        return null;
    }

    /// <summary>
    /// Abre a sessão remota no cliente oficial.
    /// AnyDesk:    AnyDesk.exe &lt;id&gt; [--with-password]  (senha via stdin)
    /// RustDesk:   rustdesk.exe --connect &lt;id&gt; [--password &lt;senha&gt;]
    /// TeamViewer: TeamViewer.exe -i &lt;id&gt; [--Password &lt;senha&gt;]
    /// RDP:        mstsc.exe /v:&lt;endereço&gt;  (usuário e senha são pedidos pelo Windows)
    /// </summary>
    public static void Launch(RemoteApp app, string exe, string id, string? password)
    {
        bool hasPassword = !string.IsNullOrEmpty(password);
        var psi = new ProcessStartInfo(exe)
        {
            UseShellExecute = false,
            WorkingDirectory = Path.GetDirectoryName(exe) ?? "",
        };

        if (app == RemoteApp.AnyDesk)
        {
            psi.ArgumentList.Add(id);
            if (hasPassword)
            {
                psi.ArgumentList.Add("--with-password");
                psi.RedirectStandardInput = true;
            }
        }
        else if (app == RemoteApp.RustDesk)
        {
            psi.ArgumentList.Add("--connect");
            psi.ArgumentList.Add(id);
            if (hasPassword)
            {
                psi.ArgumentList.Add("--password");
                psi.ArgumentList.Add(password!);
            }
        }
        else if (app == RemoteApp.TeamViewer)
        {
            psi.ArgumentList.Add("-i");
            psi.ArgumentList.Add(id);
            if (hasPassword)
            {
                psi.ArgumentList.Add("--Password");
                psi.ArgumentList.Add(password!);
            }
        }
        else
        {
            psi.ArgumentList.Add("/v:" + id);
        }

        Process? process;
        try
        {
            process = Process.Start(psi);
        }
        catch (Win32Exception ex) when (ex.NativeErrorCode == 740 && !psi.RedirectStandardInput)
        {
            // O executável exige elevação: tenta via shell (mostra o UAC).
            psi.UseShellExecute = true;
            process = Process.Start(psi);
        }

        if (process == null) throw new InvalidOperationException("O processo não foi iniciado.");

        if (psi.RedirectStandardInput)
        {
            process.StandardInput.WriteLine(password);
            process.StandardInput.Close();
        }
    }
}
