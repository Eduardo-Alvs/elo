using System.Diagnostics;
using System.IO;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Text;
using AcessoRemoto.Models;
using Microsoft.Win32;

namespace AcessoRemoto.Services;

/// <summary>
/// Instalação por usuário (sem administrador) em %LOCALAPPDATA%\Programs\Elo.
/// O instalador é o próprio Elo.exe: chamado de "Elo-Setup-*.exe" (ou com --install), ele se copia
/// para a pasta de instalação, cria os atalhos e se registra em "Aplicativos instalados".
/// </summary>
public static class Installer
{
    private const string UninstallKey = @"Software\Microsoft\Windows\CurrentVersion\Uninstall\Elo";

    /// <summary>UpgradeCode dos instaladores MSI antigos ("Acesso Remoto" 1.0–1.1 e Elo 1.2).</summary>
    private const string LegacyMsiUpgradeCode = "{0E3706D8-3AD8-429A-B5ED-863BDF4E65B8}";

    public static string InstallDir =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Programs", "Elo");

    public static string InstalledExe => Path.Combine(InstallDir, "Elo.exe");

    private static string StartMenuShortcut =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Programs), "Elo.lnk");

    private static string ImporterShortcut =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Programs), "Elo Importador.lnk");

    private static string DesktopShortcut =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory), "Elo.lnk");

    public static string Version =>
        Assembly.GetEntryAssembly()?.GetName().Version?.ToString(3) ?? "1.0.0";

    public static bool IsInstalled => File.Exists(InstalledExe);

    public static bool IsRunningInstalledCopy =>
        Environment.ProcessPath is { } p &&
        string.Equals(Path.GetFullPath(p), Path.GetFullPath(InstalledExe), StringComparison.OrdinalIgnoreCase);

    /// <summary>Este executável deve abrir o assistente de instalação?</summary>
    public static bool IsSetupLaunch(string[] args)
    {
        if (args.Contains("--install", StringComparer.OrdinalIgnoreCase)) return true;
        var name = Path.GetFileNameWithoutExtension(Environment.ProcessPath ?? "");
        return name.StartsWith("Elo-Setup", StringComparison.OrdinalIgnoreCase) ||
               name.StartsWith("Elo Setup", StringComparison.OrdinalIgnoreCase);
    }

    public static void InstallApp(bool desktopShortcut)
    {
        var source = Environment.ProcessPath ?? throw new InvalidOperationException("Executável não encontrado.");

        RemoveLegacyMsi();
        StopInstalledInstances();

        Directory.CreateDirectory(InstallDir);
        var temp = InstalledExe + ".novo";
        File.Copy(source, temp, overwrite: true);
        File.Move(temp, InstalledExe, overwrite: true);

        CreateShortcut(StartMenuShortcut);
        CreateShortcut(ImporterShortcut, "--importar",
                       "Elo Importador - traz as conexões do AnyDesk e do RustDesk para o Elo");
        if (desktopShortcut) CreateShortcut(DesktopShortcut);
        else TryDelete(DesktopShortcut);

        WriteUninstallEntry();
    }

    /// <summary>Remove programa, atalhos e registro. O histórico (%APPDATA%\AcessoRemoto) é mantido.</summary>
    public static void Uninstall()
    {
        TryDelete(StartMenuShortcut);
        TryDelete(ImporterShortcut);
        TryDelete(DesktopShortcut);
        try { Registry.CurrentUser.DeleteSubKeyTree(UninstallKey, throwOnMissingSubKey: false); } catch { }

        if (IsRunningInstalledCopy)
        {
            // Não dá para apagar o próprio executável em uso: um cmd oculto apaga a pasta após o Elo fechar.
            Process.Start(new ProcessStartInfo("cmd.exe",
                $"/c ping 127.0.0.1 -n 3 > nul & rmdir /s /q \"{InstallDir}\"")
            {
                CreateNoWindow = true,
                UseShellExecute = false,
            });
        }
        else
        {
            StopInstalledInstances();
            try { Directory.Delete(InstallDir, recursive: true); } catch { }
        }
    }

    public static void LaunchInstalled() =>
        Process.Start(new ProcessStartInfo(InstalledExe) { UseShellExecute = true, WorkingDirectory = InstallDir });

    private static void StopInstalledInstances()
    {
        foreach (var p in Process.GetProcessesByName("Elo"))
        {
            try
            {
                if (p.Id != Environment.ProcessId &&
                    string.Equals(p.MainModule?.FileName, InstalledExe, StringComparison.OrdinalIgnoreCase))
                {
                    p.CloseMainWindow();
                    if (!p.WaitForExit(3000)) p.Kill();
                }
            }
            catch { }
            finally { p.Dispose(); }
        }
    }

    private static void WriteUninstallEntry()
    {
        using var key = Registry.CurrentUser.CreateSubKey(UninstallKey);
        key.SetValue("DisplayName", "Elo");
        key.SetValue("DisplayVersion", Version);
        key.SetValue("Publisher", "Elo");
        key.SetValue("DisplayIcon", InstalledExe);
        key.SetValue("InstallLocation", InstallDir);
        key.SetValue("UninstallString", $"\"{InstalledExe}\" --uninstall");
        key.SetValue("QuietUninstallString", $"\"{InstalledExe}\" --uninstall --silent");
        key.SetValue("NoModify", 1, RegistryValueKind.DWord);
        key.SetValue("NoRepair", 1, RegistryValueKind.DWord);
        key.SetValue("EstimatedSize", (int)(new FileInfo(InstalledExe).Length / 1024), RegistryValueKind.DWord);
    }

    private static void CreateShortcut(string path, string arguments = "",
                                       string description = "Elo - acesso remoto por AnyDesk, RustDesk, TeamViewer e RDP")
    {
        var shellType = Type.GetTypeFromProgID("WScript.Shell") ?? throw new InvalidOperationException("WScript.Shell indisponível.");
        dynamic shell = Activator.CreateInstance(shellType)!;
        try
        {
            dynamic link = shell.CreateShortcut(path);
            link.TargetPath = InstalledExe;
            link.WorkingDirectory = InstallDir;
            link.IconLocation = InstalledExe + ",0";
            link.Arguments = arguments;
            link.Description = description;
            link.Save();
            Marshal.FinalReleaseComObject(link);
        }
        finally
        {
            Marshal.FinalReleaseComObject(shell);
        }
    }

    // ───────────── Instalações MSI antigas ─────────────

    [DllImport("msi.dll", CharSet = CharSet.Unicode)]
    private static extern uint MsiEnumRelatedProducts(string upgradeCode, uint reserved, uint index, StringBuilder productCode);

    private static void RemoveLegacyMsi()
    {
        var codes = new List<string>();
        for (uint i = 0; ; i++)
        {
            var sb = new StringBuilder(39);
            if (MsiEnumRelatedProducts(LegacyMsiUpgradeCode, 0, i, sb) != 0) break;
            codes.Add(sb.ToString());
        }

        foreach (var code in codes)
        {
            try
            {
                using var p = Process.Start(new ProcessStartInfo("msiexec.exe", $"/x {code} /qn")
                {
                    UseShellExecute = false,
                    CreateNoWindow = true,
                });
                p?.WaitForExit(120_000);
            }
            catch { }
        }
    }

    private static void TryDelete(string file)
    {
        try { if (File.Exists(file)) File.Delete(file); } catch { }
    }
}

/// <summary>Instala AnyDesk, RustDesk e TeamViewer pelo winget (gerenciador oficial do Windows).</summary>
public static class RemoteAppSetup
{
    public sealed record Package(RemoteApp App, string WingetId, string DownloadUrl, string Description);

    public static readonly Package[] Packages =
    {
        new(RemoteApp.AnyDesk, "AnyDesk.AnyDesk", "https://anydesk.com/pt/downloads/windows",
            "Conexão por ID de 9 ou 10 dígitos"),
        new(RemoteApp.RustDesk, "RustDesk.RustDesk", "https://github.com/rustdesk/rustdesk/releases/latest",
            "Código aberto, conexão por ID"),
        new(RemoteApp.TeamViewer, "TeamViewer.TeamViewer", "https://www.teamviewer.com/pt-br/download/windows/",
            "Conexão por ID e senha"),
    };

    /// <summary>Código de saída do winget para "já instalado / nenhuma atualização".</summary>
    private const int AlreadyInstalled = unchecked((int)0x8A15002B);

    public static bool IsInstalled(RemoteApp app) => RemoteLauncher.Detect(app) != null;

    public static bool HasWinget()
    {
        try
        {
            using var p = Process.Start(new ProcessStartInfo("winget", "--version")
            {
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardOutput = true,
            });
            if (p == null) return false;
            p.StandardOutput.ReadToEnd();
            return p.WaitForExit(15_000) && p.ExitCode == 0;
        }
        catch { return false; }
    }

    public static async Task<bool> InstallAsync(Package package)
    {
        var psi = new ProcessStartInfo("winget")
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
        };
        foreach (var a in new[] { "install", "--id", package.WingetId, "--exact", "--silent",
                                  "--accept-package-agreements", "--accept-source-agreements", "--disable-interactivity" })
            psi.ArgumentList.Add(a);

        using var p = Process.Start(psi);
        if (p == null) return false;
        var drainOut = p.StandardOutput.ReadToEndAsync();
        var drainErr = p.StandardError.ReadToEndAsync();
        await p.WaitForExitAsync();
        await Task.WhenAll(drainOut, drainErr);
        return p.ExitCode == 0 || p.ExitCode == AlreadyInstalled || IsInstalled(package.App);
    }

    public static void OpenDownloadPage(Package package) =>
        Process.Start(new ProcessStartInfo(package.DownloadUrl) { UseShellExecute = true });
}
