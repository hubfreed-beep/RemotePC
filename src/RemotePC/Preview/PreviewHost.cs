using System.Net;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using Microsoft.AspNetCore.Server.Kestrel.Https;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Server.Kestrel.Core;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using RemotePC.Host;

namespace RemotePC.Preview;

internal sealed class PreviewHost : IAsyncDisposable
{
    readonly IHost _service;
    readonly HardwareMonitor _monitor;
    readonly ScreenGrab _grab = new();
    readonly SunshineClients _clients;
    readonly DisplayHold? _display;
    readonly CancellationTokenSource _end = new();
    Task? _watch;
    public string? LastViewer { get; private set; }
    public long LastViewedAt { get; private set; }
    public PreviewHost(IPAddress bind, X509Certificate2 serverCertificate, SunshineClients clients, HardwareMonitor monitor,
        int port = Addresses.Port, DisplayHold? display = null)
    {
        if (!Addresses.Private(bind)) throw new ArgumentException("仅支持内网地址。");
        _monitor = monitor;
        _clients = clients;
        _display = display;
        _service = new HostBuilder()
            .ConfigureLogging(log => log.ClearProviders())
            .ConfigureWebHost(server => server
                .UseKestrel(o =>
                {
                    o.AddServerHeader = false;
                    o.Limits.MaxRequestBodySize = 0;
                    o.Limits.MaxConcurrentConnections = 12;
                    o.Limits.MaxRequestHeadersTotalSize = 8192;
                    o.Limits.KeepAliveTimeout = TimeSpan.FromSeconds(12);
                    o.Limits.RequestHeadersTimeout = TimeSpan.FromSeconds(5);
                    o.Listen(bind,port,listen =>
                    {
                        listen.Protocols = HttpProtocols.Http1;
                        listen.UseHttps(tls =>
                        {
                            tls.ServerCertificate = serverCertificate;
                            tls.ClientCertificateMode = ClientCertificateMode.RequireCertificate;
                            tls.ClientCertificateValidation = (certificate, _, _) => _clients.Allows(certificate);
                            tls.HandshakeTimeout = TimeSpan.FromSeconds(6);
                        });
                    });
                }).Configure(app => app.Run(Handle)))
            .Build();
    }
    public async Task StartAsync()
    {
        await _service.StartAsync().ConfigureAwait(false);
        if (_display!=null) _watch=WatchAsync(_display,_end.Token);
    }

    static async Task WatchAsync(DisplayHold display,CancellationToken ct)
    {
        using var tick=new PeriodicTimer(TimeSpan.FromSeconds(1));
        try { while (await tick.WaitForNextTickAsync(ct).ConfigureAwait(false)) display.Tick(); }
        catch(OperationCanceledException) when (ct.IsCancellationRequested) { }
    }

    bool Authorized(HttpContext c)
    {
        if (c.Connection.RemoteIpAddress is not { } ip || !Addresses.Private(ip)
            || !c.Request.IsHttps) return false;
        // Check for disabled or removed clients even on a pooled TLS connection.
        return _clients.Allows(c.Connection.ClientCertificate);
    }

    async Task Handle(HttpContext c)
    {
        c.Response.Headers.CacheControl = "no-store";
        if (!Authorized(c)) { c.Response.StatusCode = 401; return; }
        if (c.Request.Path.Value=="/v1/display")
        {
            if (!HttpMethods.IsPost(c.Request.Method)) { c.Response.StatusCode=405; return; }
            if (_display==null)
            {
                c.Response.StatusCode=403;
                c.Response.ContentType="text/plain; charset=utf-8";
                await c.Response.WriteAsync("主机当前仅允许查看。请在新版主机设置中停止共享，再重新开启。");
                return;
            }
            if (c.Request.ContentLength is >0 || c.Request.Headers.ContainsKey("Transfer-Encoding") ||
                c.Request.Headers.ContainsKey("Origin") ||
                !Guid.TryParseExact(c.Request.Headers["X-Preview-Session"].ToString(),"N",out var session))
            { c.Response.StatusCode=400; return; }
            var mode=c.Request.Headers["X-Display-Mode"].ToString();
            var client=c.Connection.ClientCertificate!.GetCertHashString(HashAlgorithmName.SHA256);
            var reply=_display.Request(client,session,mode);
            c.Response.StatusCode=reply.Status;
            if (reply.Status!=204)
            {
                c.Response.ContentType="text/plain; charset=utf-8";
                await c.Response.WriteAsync(reply.Message,c.RequestAborted);
            }
            return;
        }
        if (!HttpMethods.IsGet(c.Request.Method)) { c.Response.StatusCode=405; return; }
        LastViewer = c.Connection.RemoteIpAddress?.ToString();
        LastViewedAt = Environment.TickCount64;
        switch(c.Request.Path.Value)
        {
            case "/v1/monitor":
                var sample = await _monitor.ReadAsync(c.RequestAborted);
                await c.Response.WriteAsJsonAsync(sample,c.RequestAborted);
                break;
            case "/v1/preview":
                ScreenFrame frame;
                try { frame = _grab.Capture(); }
                catch { c.Response.StatusCode = 204; return; }
                if (frame.Jpeg.Length==0) { c.Response.StatusCode = 204; return; }
                c.Response.ContentType = "image/jpeg";
                c.Response.Headers["X-Screen-Size"] = $"{frame.Width} x {frame.Height}";
                c.Response.ContentLength = frame.Jpeg.Length;
                await c.Response.Body.WriteAsync(frame.Jpeg,c.RequestAborted);
                break;
            default: c.Response.StatusCode = 404; break;
        }
    }
    public async ValueTask DisposeAsync()
    {
        _end.Cancel();
        try { await _service.StopAsync(TimeSpan.FromSeconds(2)).ConfigureAwait(false); }
        catch (OperationCanceledException) { }
        finally
        {
            if (_watch!=null) await _watch.ConfigureAwait(false);
            var reply=_display==null ? DisplayReply.Ok : await Task.Run(_display.Stop).ConfigureAwait(false);
            _service.Dispose();
            _end.Dispose();
            if (reply.Status!=204) throw new InvalidOperationException(reply.Message);
        }
    }
}
