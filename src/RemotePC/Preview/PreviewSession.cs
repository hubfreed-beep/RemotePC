using System.Net;
using RemotePC.Host;

namespace RemotePC.Preview;

/// <summary>Use desktop pairing first. Older, previously approved hosts have a distinct TLS pin.</summary>
internal sealed class PreviewSession : IDisposable
{
    readonly IPAddress _address;
    readonly int _port;
    string? _legacy;
    PreviewClient _connection;

    internal PreviewSession(IPAddress address, PairedDesktop? pairing, string? saved, int port=Addresses.Port)
    {
        _address=address;
        _port=port;
        if (!string.IsNullOrEmpty(saved) && PreviewClient.IsValidCode(saved)) _legacy=saved;
        if (pairing!=null) _connection=new PreviewClient(address,pairing,port);
        else if (_legacy!=null) _connection=new PreviewClient(address,_legacy,port);
        else throw new InvalidOperationException("请先点击「首次配对」，在游戏电脑的 Sunshine 中确认一次 PIN。");
    }

    internal bool UsesPairing => _connection.UsesPairing;
    internal bool WrongIdentity => _connection.WrongIdentity;
    internal async Task<(byte[] Bytes,string Size)> FrameAsync(CancellationToken ct)
    {
        try
        {
            var frame=await _connection.FrameAsync(ct).ConfigureAwait(false);
            // Never allow a subsequent revocation to switch this session to legacy auth.
            _legacy=null;
            return frame;
        }
        catch(HttpRequestException) when (!ct.IsCancellationRequested && UsesPairing && WrongIdentity && _legacy!=null)
        {
            // Only a different server certificate can indicate the v1.0 endpoint.
            // A rejected client certificate or HTTP 401 must never trigger this path.
            // The original v1.0 certificate must match before any saved token is sent.
            _connection.Dispose();
            _connection=new PreviewClient(_address,_legacy,_port);
            _legacy=null;
            return await _connection.FrameAsync(ct).ConfigureAwait(false);
        }
    }
    internal Task<HardwareSnapshot> MonitorAsync(CancellationToken ct) => _connection.MonitorAsync(ct);
    internal Task<string?> HoldAsync(Guid session, int width, int height, CancellationToken ct) =>
        _connection.HoldAsync(session, width, height, ct);
    internal Task<string?> ReleaseAsync(Guid session, CancellationToken ct) =>
        _connection.ReleaseAsync(session, ct);
    public void Dispose() => _connection.Dispose();
}
