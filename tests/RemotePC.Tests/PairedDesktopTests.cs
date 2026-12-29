using System.Net;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using RemotePC.Preview;

internal static class PairedDesktopTests
{
    // Synthetic fixtures only. This suite never opens a user profile or connects to a peer.
    internal static void Run()
    {
        static X509Certificate2 MakeCert(RSA rsa, string name) =>
            new CertificateRequest($"CN={name}", rsa, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1)
                .CreateSelfSigned(DateTimeOffset.UtcNow.AddMinutes(-5), DateTimeOffset.UtcNow.AddDays(1));
        static string Encode(string pem) => "@ByteArray(" + pem.ReplaceLineEndings(@"\n") + @"\n)";

        using var clientKey = RSA.Create(2048);
        using var serverKey = RSA.Create(2048);
        using var client = MakeCert(clientKey, "Test client");
        using var server = MakeCert(serverKey, "Test server");
        var clientPem = Encode(client.ExportCertificatePem());
        var keyPem = Encode(clientKey.ExportPkcs8PrivateKeyPem());
        var serverPem = Encode(server.ExportCertificatePem());
        var ip = IPAddress.Parse("192.168.1.20");
        var general = $"[General]\r\ncertificate=\"{clientPem}\"\r\nkey=\"{keyPem}\"\r\n";
        var hosts = $"""
            [hosts]
            1\manualaddress=192.168.1.200
            1\srvcert=@ByteArray()
            2\manualaddress={ip}
            2\localaddress={ip}
            2\srvcert={serverPem}
            2\apps\1\name=Desktop
            size=2
            """;
        void ExpectValid(string text)
        {
            using var identity = PairedDesktop.FromIni(text, ip);
            if (identity == null || !identity.Certificate.HasPrivateKey ||
                !identity.Certificate.RawData.SequenceEqual(client.RawData) ||
                !identity.ServerHash.SequenceEqual(server.GetCertHash(HashAlgorithmName.SHA256)))
                throw new InvalidOperationException("Synthetic pairing was not bound to the correct TLS identities");
        }
        void Reject(string text)
        {
            using var identity = PairedDesktop.FromIni(text, ip);
            if (identity != null) throw new InvalidOperationException("Invalid synthetic pairing accepted");
        }

        ExpectValid(general + hosts);
        ExpectValid((general + hosts).Replace(@"\n", @"\r\n")
            .Replace("2\\manualaddress=", "2\\remoteaddress=").Replace("2\\localaddress=", "2\\hostname="));
        ExpectValid(general + hosts.Replace("[hosts]", "[hostsbackup]"));
        ExpectValid(general + hosts.Replace("2\\manualaddress=", "2\\hostname="));
        Reject(general + hosts.Replace("192.168.1.20", "192.168.1.21"));
        Reject(general + hosts.Replace("192.168.1.200", ip.ToString()));
        Reject(general + hosts.Replace("size=2", "size=1"));
        Reject(general + hosts.Replace("size=2", "size=nonsense"));
        Reject(general + hosts.Replace(serverPem, "@ByteArray()"));
        Reject(general + hosts + "\n2\\srvcert=" + serverPem);
        Reject(general + hosts + "\n[hostsbackup]\nsize=1\n1\\localaddress=192.168.1.42");
        Reject(general.Replace(clientPem, serverPem) + hosts);
        Reject(general.Replace(keyPem, "@ByteArray()") + hosts);
        Reject(hosts);
        Console.WriteLine("PASS  Synthetic Qt pairing, mTLS client identity, server pin and ambiguous host rejection");
    }
}
