using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text;
using System.Text.Json;
using Microsoft.Win32.SafeHandles;

namespace RemotePC.Preview;

/// <summary>Authorizes a TLS peer against a fresh, read-only Sunshine 2026.914 state snapshot.</summary>
internal sealed class SunshineClients(string statePath)
{
    const int MaxBytes = 4 * 1024 * 1024;
    const int MaxDevices = 256;
    static readonly UTF8Encoding StrictUtf8 = new(false, true);

    // Only pass the certificate authenticated by the TLS handshake. A caller-supplied
    // certificate, fingerprint, device name or UUID cannot prove ownership.
    internal bool Allows(X509Certificate2? client)
    {
        if (client is null) return false;
        try
        {
            var now = DateTime.UtcNow;
            if (now < client.NotBefore.ToUniversalTime() || now >= client.NotAfter.ToUniversalTime()
                || !LocalPath(statePath)) return false;

            // Don't prevent Sunshine from writing an unpair/disable operation. Confirm
            // the snapshot is still current after parsing, even on a pooled TLS session.
            using var file = OpenSnapshot();
            long size = file.Length;
            if (!RegularFile(file.SafeFileHandle, statePath) || size is < 1 or > MaxBytes) return false;
            var bytes = new byte[(int)size];
            try
            {
                file.ReadExactly(bytes);
                return ReadState(bytes, client.RawDataMemory.Span) && StillCurrent(bytes);
            }
            finally { CryptographicOperations.ZeroMemory(bytes); }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Security.SecurityException
            or NotSupportedException or CryptographicException or JsonException or ArgumentException
            or InvalidOperationException or FormatException or OverflowException)
        {
            // Do not log parsing exceptions or fragments of the shared Sunshine state file.
            return false;
        }
    }

    FileStream OpenSnapshot() =>
        new(statePath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete, 1);

    bool StillCurrent(ReadOnlySpan<byte> snapshot)
    {
        using var file = OpenSnapshot();
        if (!RegularFile(file.SafeFileHandle, statePath) || file.Length != snapshot.Length) return false;
        Span<byte> chunk = stackalloc byte[4096];
        try
        {
            while (!snapshot.IsEmpty)
            {
                var block = chunk[..Math.Min(chunk.Length, snapshot.Length)];
                file.ReadExactly(block);
                if (!snapshot[..block.Length].SequenceEqual(block)) return false;
                snapshot = snapshot[block.Length..];
            }
            return file.Position == file.Length;
        }
        finally { CryptographicOperations.ZeroMemory(chunk); }
    }

    static bool LocalPath(string path)
    {
        if (string.IsNullOrEmpty(path) || path.Length < 4 || !char.IsAsciiLetter(path[0])
            || path[1] != ':' || path[2] != '\\' || path.AsSpan(3).Contains(':')
            || Path.GetFullPath(path) != path || Path.GetFileName(path) != "sunshine_state.json"
            || new DriveInfo(path[..3]).DriveType != DriveType.Fixed) return false;
        for (var slash = path.IndexOf('\\', 3); slash >= 0; slash = path.IndexOf('\\', slash + 1))
            if ((File.GetAttributes(path[..slash]) & FileAttributes.ReparsePoint) != 0) return false;
        return (File.GetAttributes(path) & (FileAttributes.ReparsePoint | FileAttributes.Directory)) == 0;
    }

    static bool RegularFile(SafeFileHandle handle, string path)
    {
        // Confirm the opened handle still refers to the requested path, including
        // its ancestors, and reject aliases even if the path changed during open.
        if (!GetFileInformationByHandle(handle, out var info) || info.Links != 1) return false;
        string expected = @"\\?\" + path;
        var name = new char[expected.Length + 1];
        uint length = GetFinalPathNameByHandleW(handle, name, (uint)name.Length, 0);
        return length == expected.Length && MemoryExtensions.Equals(name.AsSpan(0, (int)length),
            expected.AsSpan(), StringComparison.OrdinalIgnoreCase);
    }

    static bool ReadState(ReadOnlySpan<byte> bytes, ReadOnlySpan<byte> peer)
    {
        _ = StrictUtf8.GetCharCount(bytes);
        var json = new Utf8JsonReader(bytes, new JsonReaderOptions { MaxDepth = 8 });
        if (!json.Read() || json.TokenType != JsonTokenType.StartObject) return false;
        bool authorized = false;
        while (json.Read() && json.TokenType == JsonTokenType.PropertyName)
        {
            // The same file may contain admin credentials. Never materialize those values.
            if (!json.ValueTextEquals("root"u8)) { json.Skip(); continue; }
            if (authorized || !json.Read() || json.TokenType != JsonTokenType.StartObject) return false;
            bool hostId = false, devices = false;
            while (json.Read() && json.TokenType == JsonTokenType.PropertyName)
            {
                if (json.ValueTextEquals("uniqueid"u8) && !hostId)
                {
                    if (!json.Read() || !json.TryGetGuid(out var id) || id == Guid.Empty) return false;
                    hostId = true;
                }
                else if (json.ValueTextEquals("named_devices"u8) && !devices)
                {
                    if (!ReadDevices(ref json, peer)) return false;
                    devices = true;
                }
                else return false; // Duplicate, legacy or unknown authorization schema.
            }
            if (!hostId || !devices || json.TokenType != JsonTokenType.EndObject) return false;
            authorized = true;
        }
        return authorized && json.TokenType == JsonTokenType.EndObject && !json.Read();
    }

    static bool ReadDevices(ref Utf8JsonReader json, ReadOnlySpan<byte> peer)
    {
        if (!json.Read() || json.TokenType != JsonTokenType.StartArray) return false;
        var ids = new HashSet<Guid>();
        var fingerprints = new HashSet<string>(StringComparer.Ordinal);
        bool allowed = false;
        while (json.Read() && json.TokenType == JsonTokenType.StartObject)
        {
            if (ids.Count >= MaxDevices) return false;
            bool hasName = false, hasId = false;
            bool? enabled = null;
            byte[]? der = null;
            while (json.Read() && json.TokenType == JsonTokenType.PropertyName)
            {
                if (json.ValueTextEquals("name"u8) && !hasName)
                {
                    if (!json.Read() || json.TokenType != JsonTokenType.String) return false;
                    hasName = true;
                }
                else if (json.ValueTextEquals("uuid"u8) && !hasId)
                {
                    if (!json.Read() || !json.TryGetGuid(out var id) || id == Guid.Empty || !ids.Add(id)) return false;
                    hasId = true;
                }
                else if (json.ValueTextEquals("enabled"u8) && enabled == null)
                {
                    if (!json.Read()) return false;
                    // Boost property_tree writes booleans as JSON strings.
                    enabled = json.TokenType switch
                    {
                        JsonTokenType.True => true,
                        JsonTokenType.False => false,
                        JsonTokenType.String when json.ValueTextEquals("true"u8) => true,
                        JsonTokenType.String when json.ValueTextEquals("false"u8) => false,
                        _ => null
                    };
                    if (enabled == null) return false;
                }
                else if (json.ValueTextEquals("cert"u8) && der == null)
                {
                    if (!json.Read() || json.TokenType != JsonTokenType.String || json.ValueSpan.Length > 32768)
                        return false;
                    var pem = json.GetString()!.AsSpan().Trim();
                    if (!PemEncoding.TryFind(pem, out var fields) || !pem[fields.Label].SequenceEqual("CERTIFICATE")
                        || fields.Location.GetOffsetAndLength(pem.Length) != (0, pem.Length)) return false;
                    der = new byte[fields.DecodedDataLength];
                    if (!Convert.TryFromBase64Chars(pem[fields.Base64Data], der, out var length)
                        || length != der.Length || X509Certificate2.GetCertContentType(der) != X509ContentType.Cert)
                        return false;
                    using var cert = new X509Certificate2(der);
                    if (!cert.RawDataMemory.Span.SequenceEqual(der)
                        || !fingerprints.Add(Convert.ToHexString(SHA256.HashData(der)))) return false;
                }
                else return false;
            }
            if (json.TokenType != JsonTokenType.EndObject || !hasName || !hasId || enabled == null || der == null)
                return false;
            if (der.AsSpan().SequenceEqual(peer)) allowed = enabled.Value;
        }
        return allowed && json.TokenType == JsonTokenType.EndArray;
    }

    [StructLayout(LayoutKind.Explicit, Size = 52)]
    struct FileInfoByHandle
    {
        [FieldOffset(40)] public uint Links;
    }
    [DllImport("kernel32.dll", ExactSpelling = true)]
    static extern bool GetFileInformationByHandle(SafeFileHandle handle, out FileInfoByHandle info);
    [DllImport("kernel32.dll", ExactSpelling = true, CharSet = CharSet.Unicode)]
    static extern uint GetFinalPathNameByHandleW(SafeFileHandle handle, [Out] char[] name, uint max, uint flags);
}
