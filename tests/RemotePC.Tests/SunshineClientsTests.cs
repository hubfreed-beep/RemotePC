using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text.Json;
using RemotePC.Preview;

internal static class SunshineClientsTests
{
    internal static void Run()
    {
        // Every identity and file in this test is synthetic. Never call a host discovery API.
        using var key = RSA.Create(2048);
        var request = new CertificateRequest("CN=RemotePC Test", key, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
        var now = DateTimeOffset.UtcNow;
        using var client = request.CreateSelfSigned(now.AddDays(-1), now.AddDays(1));
        using var other = request.CreateSelfSigned(now.AddDays(-1), now.AddDays(2));
        using var expired = request.CreateSelfSigned(now.AddDays(-2), now.AddDays(-1));
        using var future = request.CreateSelfSigned(now.AddDays(1), now.AddDays(2));
        var hostId = Guid.NewGuid();
        var id = Guid.NewGuid();
        string Device(string cert, object enabled, Guid? uuid = null) =>
            JsonSerializer.Serialize(new { name = "设备", uuid = uuid ?? id, cert, enabled });
        string State(params string[] records) =>
            "{\"ignored\":{\"value\":\"synthetic\"},\"root\":{\"uniqueid\":\"" + hostId +
            "\",\"named_devices\":[" + string.Join(',', records) + "]}}";
        var pem = client.ExportCertificatePem();
        var valid = Device(pem + "\n", "true");
        var disabled = Device(pem, "false");
        var directory = Directory.CreateTempSubdirectory("RemotePC.Clients-");
        var file = Path.Combine(directory.FullName, "sunshine_state.json");
        var alias = Path.Combine(directory.FullName, "second-name.json");
        var list = new SunshineClients(file);
        void Check(bool result, string test)
        {
            if (!result) throw new InvalidOperationException($"Unexpected Sunshine authorization result ({test}).");
        }
        void Deny(string json, string test)
        {
            File.WriteAllText(file, json);
            Check(!list.Allows(client), test);
        }
        try
        {
            Check(!list.Allows(client), "missing state");
            File.WriteAllText(file, State(valid, Device(other.ExportCertificatePem(), false, Guid.NewGuid())));
            Check(list.Allows(client), "enabled client");
            Check(!list.Allows(null) && !list.Allows(other), "missing peer and disabled peer");
            File.WriteAllText(file, State(Device(pem, true)));
            Check(list.Allows(client), "boolean true");
            Check(!list.Allows(other), "different certificate with same issuer, subject and public key");
            Deny(State(disabled), "revoked on next request");
            Deny(State(Device(pem, false)), "boolean false");
            Deny(State(), "unpaired");
            foreach (var invalid in new[] { expired, future })
            {
                File.WriteAllText(file, State(Device(invalid.ExportCertificatePem(), true)));
                Check(!list.Allows(invalid), "certificate outside validity");
            }

            Deny(State(valid, Device(pem, true, Guid.NewGuid())), "duplicate certificate");
            Deny(State(valid, Device(pem, false, Guid.NewGuid())), "conflicting entries");
            Deny(State(valid, Device(other.ExportCertificatePem(), true)), "duplicate UUID");
            Deny(State(valid, Device("bad", true, Guid.NewGuid())), "malformed sibling certificate");
            Deny(State(valid.Replace(",\"enabled\":\"true\"", "")), "missing enabled");
            Deny(State(valid.Replace("\"enabled\":", "\"enabled\":false,\"enabled\":")), "duplicate enabled");
            Deny(State(Device(pem, "yes")), "nonstandard enabled string");
            Deny(State(Device(pem, 1)), "numeric enabled");
            Deny(State(Device(pem, true, Guid.Empty)), "invalid device identifier");
            Deny(State(Device(pem + "\n" + pem, true)), "multiple PEM blocks");
            Deny(State(Device("junk\n" + pem, true)), "prefixed PEM");
            Deny(State(Device(PemEncoding.WriteString("CERTIFICATE", [.. client.RawData, 0]), true)), "trailing DER");
            Deny(State(valid).Replace("\"uniqueid\"", "\"invalid\""), "unknown schema");
            Deny(State(valid).Replace("\"named_devices\"", "\"devices\""), "legacy schema");
            Deny(State(valid).Replace("\"named_devices\"", "\"named_devices\":[],\"named_devices\""),
                "duplicate list after an empty list");
            Deny(State(valid).Replace("\"root\"", "\"root\":{},\"root\""), "duplicate root");
            Deny(State(valid) + "{}", "trailing JSON");
            Deny(State(valid)[..^1], "interrupted write");
            Deny(new string(' ', 4 * 1024 * 1024) + State(valid), "oversize");
            File.WriteAllBytes(file, [0xff, 0xfe, 0xff]);
            Check(!list.Allows(client), "invalid UTF-8");

            File.WriteAllText(file, State(valid));
            using (File.Open(file, FileMode.Open, FileAccess.Write, FileShare.None))
                Check(!list.Allows(client), "locked state");
            if (CreateHardLinkW(alias, file, 0))
            {
                Check(!list.Allows(client), "hard link");
                File.Delete(alias);
            }
            Check(list.Allows(client), "re-enabled client");
            File.Delete(file);
            Check(!list.Allows(client), "state removed after successful request");
            File.WriteAllText(alias, State(valid));
            Check(!new SunshineClients(alias).Allows(client), "unexpected file name");
            try { File.CreateSymbolicLink(file, alias); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
            if (File.Exists(file)) Check(!list.Allows(client), "symbolic link");
            Console.WriteLine("PASS  Sunshine pairing, revocation, strict certificate matching and invalid state rejection");
        }
        finally
        {
            File.Delete(file);
            File.Delete(alias);
            directory.Delete();
        }
    }

    [DllImport("kernel32.dll", ExactSpelling = true, CharSet = CharSet.Unicode)]
    static extern bool CreateHardLinkW(string name, string target, nint attributes);
}
