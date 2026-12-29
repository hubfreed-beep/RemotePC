using System.Net;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text.Json;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Logging;
using RemotePC.Preview;

internal sealed class TestPairing : IDisposable
{
    readonly RSA _clientKey = RSA.Create(2048);
    readonly RSA _serverKey = RSA.Create(2048);
    readonly X509Certificate2 _client;
    readonly X509Certificate2 _server;
    readonly Guid _hostId = Guid.NewGuid(), _clientId=Guid.NewGuid();
    internal string Folder { get; } = Directory.CreateTempSubdirectory("RemotePC-Unit-").FullName;
    internal string State => Path.Combine(Folder, "sunshine_state.json");
    static X509Certificate2 Cert(RSA key, string name) =>
        new CertificateRequest($"CN={name}",key,HashAlgorithmName.SHA256,RSASignaturePadding.Pkcs1)
            .CreateSelfSigned(DateTimeOffset.UtcNow.AddMinutes(-5),DateTimeOffset.UtcNow.AddDays(2));
    static string Encode(byte[] value) => Convert.ToBase64String(value).TrimEnd('=').Replace('+','-').Replace('/','_');
    internal string LegacyCode { get; }
    internal TestPairing()
    {
        _server=Cert(_serverKey,"Synthetic Server");
        _client=Cert(_clientKey,"Synthetic Client");
        string credentials=Directory.CreateDirectory(Path.Combine(Folder,"credentials")).FullName;
        File.WriteAllText(Path.Combine(credentials,"cacert.pem"), _server.ExportCertificatePem());
        File.WriteAllText(Path.Combine(credentials,"cakey.pem"), _serverKey.ExportPkcs8PrivateKeyPem());
        LegacyCode=$"RP1.{Encode(_server.GetCertHash(HashAlgorithmName.SHA256))}.{Encode(RandomNumberGenerator.GetBytes(24))}";
        SetEnabled(true);
    }
    internal void SetEnabled(bool enabled)
    {
        var device=new { uuid=_clientId, name="Test", cert=_client.ExportCertificatePem(), enabled=enabled?"true":"false" };
        File.WriteAllText(State,JsonSerializer.Serialize(new { root=new { uniqueid=_hostId, named_devices=new[]{device} } }));
    }
    internal PairedDesktop Pair(bool otherClient=false, bool otherHost=false)
    {
        static string Wrap(string p) => "\"@ByteArray("+p.ReplaceLineEndings(@"\n")+@"\n)""";
        using var extra=RSA.Create(2048);
        using var extraCert=Cert(extra,"Other");
        var cert=otherClient ? extraCert:_client;
        var key=otherClient ? extra:_clientKey;
        var host=otherHost ? extraCert:_server;
        var ini=$"""
            [General]
            certificate={Wrap(cert.ExportCertificatePem())}
            key={Wrap(key.ExportPkcs8PrivateKeyPem())}
            [hosts]
            1\localaddress=127.0.0.1
            1\srvcert={Wrap(host.ExportCertificatePem())}
            size=1
            """;
        return PairedDesktop.FromIni(ini,IPAddress.Loopback) ?? throw new InvalidDataException("No synthetic pairing");
    }
    internal async Task CheckMigrationAsync(int port,CancellationToken ct)
    {
        using var certificate=TlsIdentity.LoadServer(Folder);
        var builder=WebApplication.CreateSlimBuilder();
        builder.Logging.ClearProviders();
        builder.WebHost.ConfigureKestrel(options => options.Listen(IPAddress.Loopback, port, ep=>ep.UseHttps(certificate)));
        await using var host=builder.Build();
        var hits=0;
        host.MapGet("/v1/preview",(HttpContext context)=>
        {
            hits++;
            return context.Request.Headers.Authorization.ToString() == "Bearer "+LegacyCode.Split('.')[2]
                ? Results.NoContent() : Results.Unauthorized();
        });
        await host.StartAsync(ct);
        using var session=new PreviewSession(IPAddress.Loopback,Pair(otherHost:true),LegacyCode,port);
        await session.FrameAsync(ct);
        if (session.UsesPairing || hits!=1) throw new InvalidOperationException("Legacy host migration failed");
        using var existing=new PreviewSession(IPAddress.Loopback,null,LegacyCode,port);
        await existing.FrameAsync(ct);
        if (hits!=2) throw new InvalidOperationException("Previously saved access failed");
        await host.StopAsync(ct);
        Console.WriteLine("PASS  Previously paired v1.0 host works with its saved authorization, no user prompt");
    }
    public void Dispose()
    {
        _client.Dispose(); _server.Dispose();
        _clientKey.Dispose(); _serverKey.Dispose();
        File.Delete(State);
        string dir=Path.Combine(Folder,"credentials");
        File.Delete(Path.Combine(dir,"cacert.pem"));
        File.Delete(Path.Combine(dir,"cakey.pem"));
        Directory.Delete(dir);
        Directory.Delete(Folder);
    }
}
