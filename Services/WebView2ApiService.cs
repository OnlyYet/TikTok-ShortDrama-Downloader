using System.Collections.Concurrent;
using System.Text.Json;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.Wpf;

namespace ShortDramaCN.Services;

public sealed class WebView2ApiService(WebView2 browser)
{
    private readonly ConcurrentDictionary<string, TaskCompletionSource<string>> _pending = new();
    private readonly SemaphoreSlim _operationGate = new(1, 1);
    private readonly object _sessionSync = new();
    private CancellationTokenSource _sessionLifetime = new();
    private string _cookieFile = TikTokLoginService.CookieFile;
    private long _cookieRevision;
    private long _appliedCookieRevision = -1;
    private bool _signingOut;
    private bool _attached;
    private bool _initialized;

    public void SetCookieFile(string? path)
    {
        CancellationTokenSource previous;
        lock (_sessionSync)
        {
            if (_signingOut) throw new InvalidOperationException("正在退出 TikTok 会话，请稍后更改 Cookie 文件。");
            _cookieFile = path ?? "";
            _cookieRevision++;
            previous = _sessionLifetime;
            _sessionLifetime = new();
            _initialized = false;
        }
        previous.Cancel();
        previous.Dispose();
    }

    private CancellationTokenSource SessionOperation(CancellationToken ct)
    {
        lock (_sessionSync)
        {
            if (_signingOut) throw new InvalidOperationException("正在退出 TikTok 会话，请稍后重试。");
            return CancellationTokenSource.CreateLinkedTokenSource(ct, _sessionLifetime.Token);
        }
    }

    public async Task SignOutAsync(CancellationToken ct = default)
    {
        CancellationTokenSource previous;
        lock (_sessionSync)
        {
            if (_signingOut) throw new InvalidOperationException("正在退出 TikTok 会话。");
            _signingOut = true;
            _cookieFile = "";
            _cookieRevision++;
            previous = _sessionLifetime;
        }
        previous.Cancel();
        foreach (var pending in _pending.Values) pending.TrySetCanceled();
        var acquired = false;
        try
        {
            await _operationGate.WaitAsync(ct); acquired = true;
            await OnUiAsync(async () =>
            {
                _initialized = false;
                _appliedCookieRevision = -1;
                if (browser.CoreWebView2 is not { } core) return;
                core.Stop();
                core.CookieManager.DeleteAllCookies();
                await core.Profile.ClearBrowsingDataAsync(CoreWebView2BrowsingDataKinds.AllProfile);
            });
        }
        finally
        {
            if (acquired) _operationGate.Release();
            lock (_sessionSync)
            {
                if (ReferenceEquals(_sessionLifetime, previous)) _sessionLifetime = new();
                _signingOut = false;
            }
            previous.Dispose();
        }
    }

    public async Task InitializeAsync(CancellationToken ct = default)
    {
        using var operation = SessionOperation(ct); ct = operation.Token;
        await _operationGate.WaitAsync(ct);
        try { await OnUiAsync(() => InitializeCoreAsync(ct)); }
        finally { _operationGate.Release(); }
    }

    private async Task InitializeCoreAsync(CancellationToken ct)
    {
        if (browser.CoreWebView2 is null)
        {
            var env = await CoreWebView2Environment.CreateAsync(null, TikTokLoginService.UserDataFolder);
            await browser.EnsureCoreWebView2Async(env);
        }
        var core = browser.CoreWebView2 ?? throw new InvalidOperationException("WebView2 初始化失败。");
        string cookieFile; long revision;
        lock (_sessionSync) { cookieFile = _cookieFile; revision = _cookieRevision; }
        if (_appliedCookieRevision != revision)
        {
            core.CookieManager.DeleteAllCookies();
            await core.Profile.ClearBrowsingDataAsync(CoreWebView2BrowsingDataKinds.AllDomStorage);
            ct.ThrowIfCancellationRequested();
            await ImportCookiesAsync(cookieFile);
            _appliedCookieRevision = revision;
            _initialized = false;
        }
        if (_initialized) return;
        if (!_attached)
        {
            core.WebMessageReceived += OnMessage;
            core.NavigationStarting += (_, args) => { if (!IsTrustedNavigation(args.Uri)) args.Cancel = true; };
            _attached = true;
        }
        var navigation = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        void OnNavigation(object? _, CoreWebView2NavigationCompletedEventArgs args) => navigation.TrySetResult(args.IsSuccess);
        core.NavigationCompleted += OnNavigation;
        try
        {
            core.Navigate("https://www.tiktok.com/");
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
            timeout.CancelAfter(TimeSpan.FromSeconds(20));
            var loaded = await navigation.Task.WaitAsync(timeout.Token);
            if (!loaded) throw new InvalidOperationException("TikTok 首页加载失败，无法建立浏览器会话。");
            _initialized = true;
        }
        finally { core.NavigationCompleted -= OnNavigation; }
    }

    private Task ImportCookiesAsync(string path)
    {
        if (!File.Exists(path) || browser.CoreWebView2 is null) return Task.CompletedTask;
        foreach (var line in File.ReadLines(path))
        {
            var source = line.StartsWith("#HttpOnly_", StringComparison.Ordinal) ? line[10..] : line;
            if (string.IsNullOrWhiteSpace(source) || source.StartsWith('#')) continue;
            var p = source.Split('\t'); if (p.Length < 7) continue;
            var host = p[0].TrimStart('.');
            if (!host.Equals("tiktok.com", StringComparison.OrdinalIgnoreCase) && !host.EndsWith(".tiktok.com", StringComparison.OrdinalIgnoreCase)) continue;
            try
            {
                var cookie = browser.CoreWebView2.CookieManager.CreateCookie(p[5], p[6], p[0], string.IsNullOrWhiteSpace(p[2]) ? "/" : p[2]);
                cookie.IsSecure = p[3].Equals("TRUE", StringComparison.OrdinalIgnoreCase);
                if (!long.TryParse(p[4], out var expiry) || expiry < 0 || expiry > 0 && expiry <= DateTimeOffset.UtcNow.ToUnixTimeSeconds()) continue;
                if (expiry > 0) cookie.Expires = DateTimeOffset.FromUnixTimeSeconds(expiry).UtcDateTime;
                cookie.IsHttpOnly = line.StartsWith("#HttpOnly_", StringComparison.Ordinal);
                browser.CoreWebView2.CookieManager.AddOrUpdateCookie(cookie);
            }
            catch { }
        }
        return Task.CompletedTask;
    }

    public async Task<string> FetchJsonAsync(string path, IReadOnlyDictionary<string, string> query, CancellationToken ct = default)
    {
        if (!path.StartsWith("/api/", StringComparison.Ordinal) || path.StartsWith("//", StringComparison.Ordinal)) throw new InvalidOperationException("不支持的 TikTok 接口路径。");
        using var operation = SessionOperation(ct); ct = operation.Token;
        await _operationGate.WaitAsync(ct);
        try { return await OnUiAsync(() => FetchJsonCoreAsync(path, query, ct)); }
        finally { _operationGate.Release(); }
    }

    private async Task<string> FetchJsonCoreAsync(string path, IReadOnlyDictionary<string, string> query, CancellationToken ct)
    {
        await InitializeCoreAsync(ct);
        var id = Guid.NewGuid().ToString("N");
        var tcs = new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);
        _pending[id] = tcs;
        var payload = JsonSerializer.Serialize(new { id, path, query });
        var script = """
            (async()=>{
              const req=__REQUEST__;
              try {
                const app=window.__UNIVERSAL_DATA_FOR_REHYDRATION__?.__DEFAULT_SCOPE__?.['webapp.app-context']||{};
                const stable=(key,make)=>{try{const old=localStorage.getItem(key);if(old)return old;const value=make();localStorage.setItem(key,value);return value;}catch(e){return make();}};
                const deviceId=app.wid||stable('shortdrama_device_id',()=>String(Math.floor(100000000000000000+Math.random()*899999999999999999)));
                const odinId=app.odinId||stable('shortdrama_odin_id',()=>String(Math.floor(100000000000000000+Math.random()*899999999999999999)));
                const verifyFp=(document.cookie.match(/s_v_web_id=([^;]+)/)||[])[1]||stable('shortdrama_verify_fp',()=>`verify_${Math.random().toString(36).slice(2)}_${Date.now()}`);
                const q=Object.assign({
                  WebIdLastTime:app.webIdCreatedTime||'', aid:'1180', app_language:'en', app_name:'tiktok_web',
                  browser_language:'en-US', browser_name:'Mozilla', browser_online:'true', browser_platform:'Win32',
                  browser_version:(navigator.userAgent||'').replace(/^Mozilla\//,''), channel:'tiktok_web', cookie_enabled:'true',
                  coverFormat:'0', data_collection_enabled:'true', device_id:deviceId, device_platform:'web_pc',
                  focus_state:'true', from_page:'', history_len:'2', is_fullscreen:'false', is_page_visible:'true',
                  language:'en', odinId:odinId, os:'windows', priority_region:'', referer:'', region:app.region||'US',
                  root_referer:'', screen_height:'1080', screen_width:'1920', tz_name:Intl.DateTimeFormat().resolvedOptions().timeZone||'America/New_York',
                  user_is_login:'true', verifyFp:verifyFp, webcast_language:'en'
                }, req.query||{});
                if(q.storeRegion==='auto') q.storeRegion=app.region||'US';
                const url='https://www.tiktok.com'+req.path+'?'+new URLSearchParams(q).toString();
                const res=await fetch(url,{credentials:'include',headers:{accept:'application/json, text/plain, */*'}});
                const body=await res.text();
                window.chrome.webview.postMessage(JSON.stringify({id:req.id,ok:res.ok,body,status:res.status}));
              } catch(e) { window.chrome.webview.postMessage(JSON.stringify({id:req.id,ok:false,body:String(e),status:0})); }
            })();
            """.Replace("__REQUEST__", payload, StringComparison.Ordinal);
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeout.CancelAfter(TimeSpan.FromSeconds(30));
        try
        {
            await browser.CoreWebView2.ExecuteScriptAsync(script);
            return await tcs.Task.WaitAsync(timeout.Token);
        }
        finally { _pending.TryRemove(id, out _); }
    }

    public async Task<DramaPageSnapshot> ReadPageAsync(Uri uri, CancellationToken ct = default)
    {
        var trusted = TikTokLinkRules.TryParse(uri.AbsoluteUri) ?? throw new InvalidOperationException("仅能打开 TikTok / PineDrama 页面。");
        using var operation = SessionOperation(ct); ct = operation.Token;
        await _operationGate.WaitAsync(ct);
        try
        {
            return await OnUiAsync(async () =>
            {
                await InitializeCoreAsync(ct);
                try
                {
                    await NavigateCoreAsync(trusted, ct);
                    const string script = """
                        (()=>{
                          let data=window.__UNIVERSAL_DATA_FOR_REHYDRATION__;
                          if(!data){try{data=JSON.parse(document.getElementById('__UNIVERSAL_DATA_FOR_REHYDRATION__')?.textContent||'null');}catch{}}
                          return JSON.stringify(data||{});
                        })();
                        """;
                    var content = "{}";
                    for (var attempt = 0; attempt < 4; attempt++)
                    {
                        ct.ThrowIfCancellationRequested();
                        var raw = await browser.CoreWebView2.ExecuteScriptAsync(script);
                        content = JsonSerializer.Deserialize<string>(raw) ?? "{}";
                        if (content != "{}" && content != "null") break;
                        await Task.Delay(500, ct);
                    }
                    var final = TikTokLinkRules.TryParse(browser.CoreWebView2.Source) ?? throw new InvalidOperationException("页面跳转到了不支持的站点。");
                    return new DramaPageSnapshot(final, content);
                }
                finally
                {
                    // All API fetches share this gate, so none can be invalidated by this navigation.
                    _initialized = false;
                    try { if (!ct.IsCancellationRequested) { await NavigateCoreAsync(new Uri("https://www.tiktok.com/"), ct); _initialized = true; } }
                    catch { browser.CoreWebView2.Stop(); }
                }
            });
        }
        finally { _operationGate.Release(); }
    }

    private async Task NavigateCoreAsync(Uri uri, CancellationToken ct)
    {
        var core = browser.CoreWebView2 ?? throw new InvalidOperationException("浏览器会话尚未初始化。");
        var completed = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        void OnStarting(object? sender, CoreWebView2NavigationStartingEventArgs args)
        {
            if (IsTrustedNavigation(args.Uri)) return;
            args.Cancel = true;
            completed.TrySetException(new InvalidOperationException("链接跳转到了不支持的站点或协议。"));
        }
        void OnCompleted(object? sender, CoreWebView2NavigationCompletedEventArgs args) => completed.TrySetResult(args.IsSuccess);
        core.NavigationStarting += OnStarting; core.NavigationCompleted += OnCompleted;
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct); timeout.CancelAfter(TimeSpan.FromSeconds(20));
        try
        {
            core.Navigate(uri.AbsoluteUri);
            if (!await completed.Task.WaitAsync(timeout.Token)) throw new InvalidOperationException("TikTok 页面加载失败，请检查网络和登录会话。");
        }
        finally { core.NavigationStarting -= OnStarting; core.NavigationCompleted -= OnCompleted; core.Stop(); }
    }

    private static bool IsTrustedNavigation(string uri) => Uri.TryCreate(uri, UriKind.Absolute, out var parsed) && parsed.Scheme == "https" && TikTokLinkRules.TryParse(uri) is not null;
    private async Task OnUiAsync(Func<Task> action)
    {
        if (browser.Dispatcher.CheckAccess()) await action();
        else await browser.Dispatcher.InvokeAsync(action).Task.Unwrap();
    }
    private async Task<T> OnUiAsync<T>(Func<Task<T>> action)
    {
        if (browser.Dispatcher.CheckAccess()) return await action();
        return await browser.Dispatcher.InvokeAsync(action).Task.Unwrap();
    }

    private void OnMessage(object? sender, CoreWebView2WebMessageReceivedEventArgs e)
    {
        try
        {
            using var doc = JsonDocument.Parse(e.TryGetWebMessageAsString());
            var root = doc.RootElement;
            if (!root.TryGetProperty("id", out var idNode)) return;
            var id = idNode.GetString(); if (id is null || !_pending.TryGetValue(id, out var tcs)) return;
            var ok = root.TryGetProperty("ok", out var okNode) && okNode.GetBoolean();
            var body = root.TryGetProperty("body", out var bodyNode) ? bodyNode.GetString() ?? "" : "";
            if (!ok) tcs.TrySetException(new HttpRequestException($"WebView2 请求失败，HTTP {root.GetProperty("status").GetInt32()}：{body}"));
            else tcs.TrySetResult(body);
        }
        catch { }
    }
}
