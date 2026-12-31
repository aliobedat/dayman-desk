namespace DaymanDesk.Core;

/// <summary>
/// Our calls go straight to the server (looking for a proxy can hold every call up for seconds when the internet is off). A network that lets
/// nobody out but through its proxy: when the straight way fails and Windows has a proxy, the call goes through it, and so do the next
/// ones until that way fails. The connection is the same HTTPS either way: the proxy sees the server's name, nothing else.
/// </summary>
public sealed class ProxyFallback : HttpMessageHandler
{
    readonly HttpMessageInvoker _direct;
    readonly Func<HttpMessageHandler?> _proxy;
    HttpMessageInvoker? _through;
    volatile bool _useProxy;

    /// <param name="proxy">The way through Windows' proxy, null while Windows has none.</param>
    public ProxyFallback(HttpMessageHandler direct, Func<HttpMessageHandler?> proxy) { _direct = new HttpMessageInvoker(direct); _proxy = proxy; }

    /// <summary>The server was reached the other way than last time: true, through the proxy.</summary>
    public event Action<bool>? Changed;

    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
    {
        bool through = _useProxy && _through != null;
        try { return Reached(await (through ? _through! : _direct).SendAsync(request, ct).ConfigureAwait(false), through); }
        catch (Exception ex) when (ex is HttpRequestException or OperationCanceledException)
        {
            if (!through && !HasProxy()) throw;
            // No time left for this call: the next one takes the other way.
            if (ex is OperationCanceledException || ct.IsCancellationRequested) { _useProxy = !through; throw; }
        }
        var res = await (through ? _direct : _through!).SendAsync(request, ct).ConfigureAwait(false);
        _useProxy = !through;
        return Reached(res, !through);
    }

    bool _last;

    HttpResponseMessage Reached(HttpResponseMessage res, bool through)
    {
        if (_last != through) { _last = through; Changed?.Invoke(through); }
        return res;
    }

    bool HasProxy()
    {
        if (_through == null && _proxy() is { } way) _through = new HttpMessageInvoker(way);
        return _through != null;
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing) { _direct.Dispose(); _through?.Dispose(); }
        base.Dispose(disposing);
    }
}
