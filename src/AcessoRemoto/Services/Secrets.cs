using System.IO;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;

namespace AcessoRemoto.Services;

/// <summary>
/// Senhas guardadas no histórico, criptografadas com AES-GCM.
/// A chave fica em &lt;pasta de dados&gt;/chave.bin: no Windows protegida pelo DPAPI (só o seu usuário
/// do Windows abre); no Linux com permissão só para o dono (600).
/// Em pacotes .elo as senhas usam outra chave, derivada da senha do pacote (PBKDF2).
/// </summary>
public static class Secrets
{
    private const string Prefix = "v1:";
    private static byte[]? _key;

    private static string KeyFile => Path.Combine(Storage.Folder, "chave.bin");

    public static string Protect(string plain) => Prefix + Convert.ToBase64String(Encrypt(LocalKey(), Encoding.UTF8.GetBytes(plain)));

    /// <summary>A senha em texto, ou null se não der para abrir (outra máquina/usuário).</summary>
    public static string? Reveal(string? stored)
    {
        if (string.IsNullOrEmpty(stored) || !stored.StartsWith(Prefix)) return null;
        try { return Encoding.UTF8.GetString(Decrypt(LocalKey(), Convert.FromBase64String(stored[Prefix.Length..]))); }
        catch { return null; }
    }

    // ── Pacotes ──

    public const int Iterations = 200_000;

    public static byte[] PackageKey(string password, byte[] salt) =>
        Rfc2898DeriveBytes.Pbkdf2(Encoding.UTF8.GetBytes(password), salt, Iterations, HashAlgorithmName.SHA256, 32);

    public static byte[] Encrypt(byte[] key, byte[] plain)
    {
        var nonce = RandomNumberGenerator.GetBytes(12);
        var cipher = new byte[plain.Length];
        var tag = new byte[16];
        using (var aes = new AesGcm(key, 16)) aes.Encrypt(nonce, plain, cipher, tag);
        return nonce.Concat(tag).Concat(cipher).ToArray();
    }

    /// <summary>Lança CryptographicException se a chave estiver errada.</summary>
    public static byte[] Decrypt(byte[] key, byte[] data)
    {
        if (data.Length < 28) throw new CryptographicException("Dados incompletos.");
        var plain = new byte[data.Length - 28];
        using (var aes = new AesGcm(key, 16)) aes.Decrypt(data.AsSpan(0, 12), data.AsSpan(28), data.AsSpan(12, 16), plain);
        return plain;
    }

    // ── Chave local ──

    private static byte[] LocalKey()
    {
        if (_key != null) return _key;
        if (File.Exists(KeyFile))
        {
            var raw = File.ReadAllBytes(KeyFile);
            return _key = OperatingSystem.IsWindows() ? Dpapi.Unprotect(raw) : raw;
        }

        var key = RandomNumberGenerator.GetBytes(32);
        Directory.CreateDirectory(Storage.Folder);
        File.WriteAllBytes(KeyFile, OperatingSystem.IsWindows() ? Dpapi.Protect(key) : key);
        if (!OperatingSystem.IsWindows())
            File.SetUnixFileMode(KeyFile, UnixFileMode.UserRead | UnixFileMode.UserWrite);
        return _key = key;
    }

    /// <summary>CryptProtectData/CryptUnprotectData do Windows (escopo do usuário).</summary>
    private static class Dpapi
    {
        [StructLayout(LayoutKind.Sequential)]
        private struct Blob { public int Size; public IntPtr Data; }

        [DllImport("crypt32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
        private static extern bool CryptProtectData(ref Blob input, string? desc, IntPtr entropy, IntPtr reserved,
                                                    IntPtr prompt, int flags, ref Blob output);

        [DllImport("crypt32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
        private static extern bool CryptUnprotectData(ref Blob input, IntPtr desc, IntPtr entropy, IntPtr reserved,
                                                      IntPtr prompt, int flags, ref Blob output);

        [DllImport("kernel32.dll")]
        private static extern IntPtr LocalFree(IntPtr mem);

        private const int UiForbidden = 0x1;

        public static byte[] Protect(byte[] data) => Run(data, protect: true);
        public static byte[] Unprotect(byte[] data) => Run(data, protect: false);

        private static byte[] Run(byte[] data, bool protect)
        {
            var handle = GCHandle.Alloc(data, GCHandleType.Pinned);
            try
            {
                var input = new Blob { Size = data.Length, Data = handle.AddrOfPinnedObject() };
                var output = new Blob();
                bool ok = protect
                    ? CryptProtectData(ref input, "Elo", IntPtr.Zero, IntPtr.Zero, IntPtr.Zero, UiForbidden, ref output)
                    : CryptUnprotectData(ref input, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero, UiForbidden, ref output);
                if (!ok) throw new CryptographicException(Marshal.GetLastWin32Error());
                var result = new byte[output.Size];
                Marshal.Copy(output.Data, result, 0, output.Size);
                LocalFree(output.Data);
                return result;
            }
            finally { handle.Free(); }
        }
    }
}
