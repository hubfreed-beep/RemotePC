using System.Globalization;
using System.Net;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text;

namespace RemotePC.Preview;

/// <summary>One mTLS session using the identity of RemotePC's own portable Moonlight client.</summary>
internal sealed class PairedDesktop : IDisposable
{
    const int MaxSize = 4 * 1024 * 1024;
    internal X509Certificate2 Certificate { get; }
    internal byte[] ServerHash { get; }

    private PairedDesktop(X509Certificate2 certificate, byte[] serverHash)
    {
        Certificate = certificate;
        ServerHash = serverHash;
    }

    public void Dispose() => Certificate.Dispose();

    internal static PairedDesktop? Open(IPAddress ip)
    {
        if (!Addresses.Private(ip)) return null;
        try
        {
            // MoonlightClient.Start sets this exact working directory for portable mode.
            // Never search other Moonlight profiles, registries or caller-supplied locations.
            var root = LocalStore.DirectoryPath;
            if (!Path.IsPathFullyQualified(root) || root.StartsWith(@"\\", StringComparison.Ordinal)) return null;
            var dir = Path.Combine(root, "Moonlight");
            var marker = Path.Combine(dir, "portable.dat");
            var profile = Path.Combine(dir, "Moonlight Game Streaming Project");
            var ini = Path.Combine(profile, "Moonlight.ini");
            foreach (var path in new[] { root, dir, marker, profile, ini })
                if (File.GetAttributes(path).HasFlag(FileAttributes.ReparsePoint)) return null;
            if (!File.Exists(marker)) return null;
            using var stream = File.Open(ini, FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete);
            if (stream.Length is < 1 or > MaxSize) return null;
            using var reader = new StreamReader(stream, new UTF8Encoding(false, true), false);
            return FromIni(reader.ReadToEnd(), ip);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException
            or System.Security.SecurityException or NotSupportedException) { return null; }
    }

    // Moonlight Qt 6.2 saves srvcert only after validating the pairing exchange.
    // The server must still verify this client's current authorization on every request.
    internal static PairedDesktop? FromIni(string text, IPAddress ip)
    {
        if (string.IsNullOrEmpty(text) || text.Length > MaxSize || text.Contains('\0')) return null;
        try
        {
            var values = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            using var lines = new StringReader(text.TrimStart('\uFEFF'));
            string section = "";
            while (lines.ReadLine() is { } raw)
            {
                var line = raw.Trim();
                if (line.StartsWith('['))
                {
                    if (!line.EndsWith(']')) return null;
                    section = line[1..^1].ToLowerInvariant();
                    continue;
                }
                if (section is not ("general" or "hosts" or "hostsbackup")) continue;
                int separator = line.IndexOf('=');
                if (separator <= 0 || line[0] is ';' or '#') continue;
                var name = line[..separator].Trim();
                if (section == "general" && name is not ("certificate" or "key")) continue;
                if (!values.TryAdd(section + "/" + name, line[(separator + 1)..].Trim())) return null;
            }

            // Mirror ComputerManager's interrupted-write recovery. Qt INI array indices start at 1.
            int Count(string group) => int.Parse(values.GetValueOrDefault(group + "/size", "0"),
                NumberStyles.None, CultureInfo.InvariantCulture);
            string hosts = Count("hostsbackup") > 0 ? "hostsbackup" : "hosts";
            int count = Count(hosts);
            if (count is < 1 or > 4096) return null;
            string? match = null;
            string address = ip.ToString();
            for (int i = 1; i <= count; i++)
            {
                string prefix = $@"{hosts}/{i}\";
                if (values.GetValueOrDefault(prefix + "manualaddress") != address &&
                    values.GetValueOrDefault(prefix + "localaddress") != address &&
                    values.GetValueOrDefault(prefix + "remoteaddress") != address) continue;
                if (match != null) return null;
                match = prefix;
            }
            if (match == null) return null;
            string Pem(string key, string label)
            {
                var raw = values.GetValueOrDefault(key, "");
                if (raw.Length >= 2 && raw[0] == '"' && raw[^1] == '"') raw = raw[1..^1];
                const string prefix = "@ByteArray(";
                if (!raw.StartsWith(prefix, StringComparison.Ordinal) || !raw.EndsWith(')'))
                    throw new FormatException();
                // Qt escapes PEM line endings and quotes the whole value when it contains '='.
                var pem = raw[prefix.Length..^1].Replace(@"\r", "\r").Replace(@"\n", "\n").Trim();
                if (!PemEncoding.TryFind(pem, out var fields) || pem[fields.Label] != label ||
                    fields.Location.GetOffsetAndLength(pem.Length) != (0, pem.Length))
                    throw new FormatException();
                return pem;
            }
            using var server = X509Certificate2.CreateFromPem(Pem(match + "srvcert", "CERTIFICATE"));
            var now = DateTime.Now;
            if (now < server.NotBefore || now >= server.NotAfter) return null;
            var pin = server.GetCertHash(HashAlgorithmName.SHA256);
            var client = TlsIdentity.Import(Pem("general/certificate", "CERTIFICATE"), Pem("general/key", "PRIVATE KEY"));
            if (client.HasPrivateKey && now >= client.NotBefore && now < client.NotAfter)
                return new PairedDesktop(client, pin);
            client.Dispose();
            return null;
        }
        catch (Exception ex) when (ex is FormatException or OverflowException or CryptographicException
            or ArgumentException or InvalidOperationException or NotSupportedException) { return null; }
    }
}
