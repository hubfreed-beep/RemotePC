using System.Globalization;

namespace RemotePC.Host;

internal readonly record struct DisplayReply(int Status, string Message = "")
{
    internal static DisplayReply Ok => new(204);
}

// One authenticated viewer can temporarily own the primary display. The client renews
// while preview frames arrive, independently of Moonlight's lifetime.
internal sealed class DisplayHold(IPreviewDisplay display, Func<long> milliseconds)
{
    readonly object _gate = new();
    (string Client, Guid Session)? _owner;
    DisplayMode? _original, _applied;
    long _expires, _retryUntil;
    bool _stopped;
    internal const int TimeoutMs = 12_000;
    internal bool Active { get { lock (_gate) return _owner != null; } }

    internal static bool Parse(string mode, out int w, out int h)
    {
        w=h=0;
        int x=mode.IndexOf('x');
        return x is >=3 and <=4 && mode.Length-x is >=4 and <=5 &&
            int.TryParse(mode.AsSpan(0,x),NumberStyles.None,CultureInfo.InvariantCulture,out w) &&
            int.TryParse(mode.AsSpan(x+1),NumberStyles.None,CultureInfo.InvariantCulture,out h) &&
            w is >=640 and <=8192 && h is >=360 and <=8192 && w%2==0 && h%2==0 &&
            mode==FormattableString.Invariant($"{w}x{h}");
    }

    internal DisplayReply Request(string client, Guid session, string mode)
    {
        lock (_gate)
        {
            if (_stopped) return new(503,"主机正在停止共享。");
            if (session==Guid.Empty || string.IsNullOrEmpty(client)) return new(422,"请重新开启预览。");
            Expire();
            var owner=(client,session);
            if (_owner!=null && _owner!=owner) return new(409,"另一预览窗口正在保持主屏分辨率。");
            if (mode=="release")
                return _owner==null && _original==null ? DisplayReply.Ok : Restore();
            if (!Parse(mode,out int w,out int h)) return new(422,"请使用有效的偶数分辨率。");
            if (_owner==null && _original!=null) return new(503,"主机正在恢复先前的显示模式。");

            try
            {
                var current=display.Read();
                if (_original is { } baseline && current.Device!=baseline.Device)
                    return new(409,"主屏已更换，请先停止预览并检查主机显示器。");
                bool matched=current.Width==w && current.Height==h;
                if (_original==null)
                {
                    // If preview starts mid-stream, Windows may still have the pre-stream
                    // resolution saved while the visible desktop already matches the target.
                    var saved=matched ? display.Saved() : null;
                    _original=saved is { } s && s.Device==current.Device &&
                        (s.Width!=current.Width || s.Height!=current.Height) ? s : current;
                }
                if (!matched)
                {
                    // Sunshine can independently restore the desktop after a stream ends.
                    // When we joined an already-matching stream, remember that restored mode.
                    if (_applied is { } prior && prior==_original && prior.Width==w && prior.Height==h)
                        _original=current;
                    var target=current with { Width=w, Height=h, Hz=_original.Value.Hz };
                    display.Set(target);
                    _applied=target;
                    current=display.Read();
                    if (current.Device!=target.Device || current.Width!=w || current.Height!=h)
                        throw new InvalidOperationException("主屏没有切换到所选分辨率，请检查显示模式。");
                }
                _applied=current;
                _owner=owner;
                _expires=milliseconds()+TimeoutMs;
                return DisplayReply.Ok;
            }
            catch (Exception ex)
            {
                if (_owner==null && _applied==null) _original=null;
                else Restore();
                return new(503,ex is InvalidOperationException ? ex.Message : "主机无法切换显示模式。");
            }
        }
    }

    DisplayReply Restore()
    {
        _owner=null;
        if (_original is not { } original) return DisplayReply.Ok;
        try
        {
            var current=display.Read();
            // Never write to a different monitor or undo an unrelated manual mode change.
            if (current.Device!=original.Device)
                throw new InvalidOperationException("显示设备已变化。");
            if (_applied is { } last && current.Width==last.Width && current.Height==last.Height && current!=original)
            {
                display.Set(original);
                var restored=display.Read();
                if (restored.Device!=original.Device || restored.Width!=original.Width || restored.Height!=original.Height)
                    throw new InvalidOperationException("显示器尚未就绪。");
            }
            Reset();
            return DisplayReply.Ok;
        }
        catch
        {
            // A short RDP handoff or display reconnect must not lose the original mode.
            _retryUntil=_retryUntil==0 ? milliseconds()+60_000 : _retryUntil;
            if (milliseconds()>=_retryUntil) Reset();
            return new(503,"暂时无法恢复主屏，请检查主机显示器及登录状态。");
        }
    }
    void Reset() { _original=null; _applied=null; _retryUntil=0; }
    void Expire()
    {
        if ((_owner!=null && milliseconds()>=_expires) || (_owner==null && _original!=null))
            Restore();
    }
    internal void Tick() { lock (_gate) { if (!_stopped) Expire(); } }
    internal DisplayReply Stop()
    {
        lock (_gate) { _stopped=true; return Restore(); }
    }
}
