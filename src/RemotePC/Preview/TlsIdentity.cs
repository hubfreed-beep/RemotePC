using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text;
using System.Text.RegularExpressions;

namespace RemotePC.Preview;

internal static class TlsIdentity
{
    // Schannel on Windows needs a key container. Do not use PersistKeySet,
    // install a certificate, or write the PKCS#12 envelope to disk.
    internal static X509Certificate2 Import(string certPem, string keyPem) =>
        ImportCore(certPem, keyPem);

    static X509Certificate2 ImportCore(ReadOnlySpan<char> certPem, ReadOnlySpan<char> keyPem)
    {
        using var original = X509Certificate2.CreateFromPem(certPem, keyPem);
        if (original.NotBefore > DateTime.Now || original.NotAfter <= DateTime.Now)
            throw new CryptographicException("配对证书不在有效期内。");
        var data = original.Export(X509ContentType.Pkcs12);
        try { return new X509Certificate2(data, (string?)null, X509KeyStorageFlags.UserKeySet); }
        finally { CryptographicOperations.ZeroMemory(data); }
    }

    internal static X509Certificate2 LoadServer(string folder)
    {
        // Support the bundled Sunshine's standard layout only. In particular, never
        // follow key or state paths supplied by a web request or by a custom config.
        var conf = Path.Combine(folder, "sunshine.conf");
        if (File.Exists(conf))
        {
            CheckFile(conf, 1024 * 1024);
            if (Regex.IsMatch(File.ReadAllText(conf), @"(?im)^\s*(cert|pkey|file_state)\s*="))
                throw new InvalidOperationException("预览共享仅支持 Sunshine 默认的证书和配对文件路径。");
        }
        var credentials = Path.Combine(folder, "credentials");
        if ((File.GetAttributes(folder) & FileAttributes.ReparsePoint) != 0 ||
            (File.GetAttributes(credentials) & FileAttributes.ReparsePoint) != 0)
            throw new IOException("请使用 Sunshine 的标准配置目录。");
        var cert = Path.Combine(credentials, "cacert.pem");
        var key = Path.Combine(credentials, "cakey.pem");
        CheckFile(cert, 32768);
        CheckFile(key, 32768);
        CheckFile(Path.Combine(folder, "sunshine_state.json"), 4 * 1024 * 1024);
        var raw = File.ReadAllBytes(key);
        char[]? pem = null;
        try
        {
            pem = Encoding.ASCII.GetChars(raw);
            return ImportCore(File.ReadAllText(cert), pem);
        }
        finally
        {
            CryptographicOperations.ZeroMemory(raw);
            if (pem != null) Array.Clear(pem);
        }
    }

    static void CheckFile(string path, long maximum)
    {
        var info = new FileInfo(path);
        if (!info.Exists || info.Length > maximum || (info.Attributes & FileAttributes.ReparsePoint) != 0)
            throw new IOException("请先完成 Sunshine 设置和首次配对，确认使用默认配置目录。");
    }
}
