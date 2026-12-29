using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text;
using RemotePC.Host;

namespace RemotePC.Preview;

internal sealed class PreviewClient : IDisposable
{
    readonly HttpClient _client;
    readonly PairedDesktop? _paired;
    volatile bool _receivedFrame, _displayUnsupported;
    const string Upgrade = "请将游戏电脑上的 RemotePC 升级到 1.2 或更高版本，并确认已完成桌面配对。";
    public bool UsesPairing => _paired != null;
    public volatile bool WrongIdentity;
    internal const int CodeLength = 80;
    internal static bool IsValidCode(string code) => TryParseCode(code, out _, out _);

    static bool TryParseCode(string code, out byte[] pin, out string secret)
    {
        pin = [];
        secret = "";
        code = code.Trim();
        if (code.Length != CodeLength) return false;
        var parts = code.Split('.');
        if (parts.Length != 3 || parts[0] != "RP1" || parts[1].Length != 43 || parts[2].Length != 32)
            return false;
        try
        {
            pin = LegacyCode.Decode(parts[1]);
            secret = parts[2];
            return pin.Length == 32 && LegacyCode.Decode(secret).Length == 24;
        }
        catch (FormatException) { return false; }
    }

    // Used only for a previously authenticated v1.0 host during migration.
    internal PreviewClient(IPAddress ip, string code, int port = Addresses.Port)
    {
        if (!Addresses.Private(ip)) throw new ArgumentException("仅支持内网地址。");
        if (!TryParseCode(code, out var pin, out var secret))
            throw new ArgumentException("旧版预览授权不可用。");
        _client=Connect(ip,port,pin,null);
        _client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer",secret);
    }

    public PreviewClient(IPAddress ip, PairedDesktop paired, int port = Addresses.Port)
    {
        if (!Addresses.Private(ip)) throw new ArgumentException("仅支持内网地址。");
        _paired=paired;
        _client=Connect(ip,port,paired.ServerHash,paired.Certificate);
    }

    HttpClient Connect(IPAddress ip, int port, byte[] pin, X509Certificate2? identity)
    {
        var handler = new HttpClientHandler
        {
            UseProxy = false, AllowAutoRedirect = false, UseCookies = false,
            ClientCertificateOptions=ClientCertificateOption.Manual,
            ServerCertificateCustomValidationCallback = (_,cert,_,_) => Validate(cert,pin)
        };
        if(identity != null) handler.ClientCertificates.Add(identity);
        return new HttpClient(handler)
        {
            BaseAddress = new Uri($"https://{ip}:{port}/"),
            Timeout = TimeSpan.FromSeconds(5), MaxResponseContentBufferSize = 2_000_000
        };
    }
    bool Validate(X509Certificate2? cert,byte[] pin)
    {
        if (cert != null && cert.NotBefore <= DateTime.Now && cert.NotAfter > DateTime.Now &&
            CryptographicOperations.FixedTimeEquals(cert.GetCertHash(HashAlgorithmName.SHA256), pin)) return true;
        WrongIdentity = true;
        return false;
    }
    public async Task<HardwareSnapshot> MonitorAsync(CancellationToken ct)
    {
        using var result = await _client.GetAsync("v1/monitor",ct).ConfigureAwait(false);
        result.EnsureSuccessStatusCode();
        return await result.Content.ReadFromJsonAsync<HardwareSnapshot>(ct).ConfigureAwait(false) ?? throw new InvalidDataException();
    }
    public async Task<(byte[] Bytes,string Size)> FrameAsync(CancellationToken ct)
    {
        using var result = await _client.GetAsync("v1/preview",ct).ConfigureAwait(false);
        result.EnsureSuccessStatusCode();
        if (result.StatusCode == HttpStatusCode.NoContent) return ([], "");
        var bytes = await result.Content.ReadAsByteArrayAsync(ct).ConfigureAwait(false);
        string size = result.Headers.TryGetValues("X-Screen-Size",out var sizes) ? sizes.FirstOrDefault() ?? "" : "";
        if (bytes.Length != 0) _receivedFrame = true;
        return (bytes, size.Replace('x','×'));
    }

    internal Task<string?> HoldAsync(Guid session, int width, int height, CancellationToken ct) =>
        DisplayAsync(session, FormattableString.Invariant($"{width}x{height}"), ct);

    internal Task<string?> ReleaseAsync(Guid session, CancellationToken ct) =>
        DisplayAsync(session, "release", ct);

    async Task<string?> DisplayAsync(Guid session, string mode, CancellationToken ct)
    {
        // Never send display commands using a legacy bearer token, even during migration.
        if (!UsesPairing || _displayUnsupported) return Upgrade;
        if (!_receivedFrame) return "请等待首帧预览画面，再调整主机分辨率。";
        if (session == Guid.Empty) return "预览会话无效，请重新开启预览。";

        using var request = new HttpRequestMessage(HttpMethod.Post, "v1/display");
        request.Headers.Add("X-Preview-Session", session.ToString("N"));
        request.Headers.Add("X-Display-Mode", mode);
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeout.CancelAfter(_client.Timeout);
        using var result = await _client.SendAsync(request, HttpCompletionOption.ResponseHeadersRead,
            timeout.Token).ConfigureAwait(false);
        if (result.StatusCode == HttpStatusCode.NoContent) return null;
        if (result.StatusCode is HttpStatusCode.Unauthorized or HttpStatusCode.NotFound or HttpStatusCode.MethodNotAllowed)
        {
            _displayUnsupported = true;
            return Upgrade;
        }
        var fallback = result.StatusCode switch
        {
            HttpStatusCode.Conflict => "主机显示设置正在使用中，请稍后重试。",
            HttpStatusCode.UnprocessableEntity => "主机显示器不支持此分辨率，请选择其他分辨率。",
            HttpStatusCode.ServiceUnavailable => "主机暂时无法调整显示设置，请检查显示器和登录状态。",
            HttpStatusCode.Forbidden => "主机未允许预览时调整分辨率，请检查主机设置。",
            _ => null
        };
        if (fallback == null) return $"主机未确认显示设置（HTTP {(int)result.StatusCode}）。";

        // Only surface a short, single-line plain-text response from the pinned host.
        const int limit = 768;
        if (result.Content.Headers.ContentLength is > limit ||
            !string.Equals(result.Content.Headers.ContentType?.MediaType, "text/plain", StringComparison.OrdinalIgnoreCase))
            return fallback;
        await using var stream = await result.Content.ReadAsStreamAsync(timeout.Token).ConfigureAwait(false);
        var buffer = new byte[limit + 1];
        int count = await stream.ReadAtLeastAsync(buffer, buffer.Length, false, timeout.Token).ConfigureAwait(false);
        if (count is 0 or > limit) return fallback;
        string message = Encoding.UTF8.GetString(buffer, 0, count).Trim();
        return message.Length is > 0 and <= 180 && !message.Any(c => char.IsControl(c) || c == '\uFFFD'
            || char.GetUnicodeCategory(c) == System.Globalization.UnicodeCategory.Format) ? message : fallback;
    }

    public void Dispose()
    {
        _client.Dispose();
        _paired?.Dispose();
    }
}
