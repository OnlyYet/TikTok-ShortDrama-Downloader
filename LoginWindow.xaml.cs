using System.Windows;
using Microsoft.Web.WebView2.Core;
using ShortDramaCN.Services;

namespace ShortDramaCN;

public partial class LoginWindow : Window
{
    public string CookiePath { get; private set; } = TikTokLoginService.CookieFile;
    private bool _saved;
    public bool SessionSaved => _saved;
    private bool _closed;
    public LoginWindow()
    {
        InitializeComponent();
        Loaded += LoginWindow_Loaded;
        Closed += (_, _) => { _closed = true; Browser.Dispose(); };
    }

    private async void LoginWindow_Loaded(object sender, RoutedEventArgs e)
    {
        try
        {
            var environment = await CoreWebView2Environment.CreateAsync(null, TikTokLoginService.LoginUserDataFolder);
            if (_closed) return;
            await Browser.EnsureCoreWebView2Async(environment);
            if (_closed) return;
            Browser.CoreWebView2.NavigationCompleted += (_, args) => StatusText.Text = args.IsSuccess ? "请在页面中完成 TikTok 登录，完成后点击右上角按钮。" : $"页面加载失败：{args.WebErrorStatus}";
            Browser.CoreWebView2.Navigate("https://www.tiktok.com/login");
        }
        catch (Exception ex) { if (!_closed) StatusText.Text = "WebView2 初始化失败：" + ex.Message; }
    }

    private async void Save_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            if (Browser.CoreWebView2 is null) throw new InvalidOperationException("浏览器尚未初始化。");
            SaveButton.IsEnabled = false;
            var count = await TikTokLoginService.SaveCookiesAsync(Browser.CoreWebView2.CookieManager);
            CookiePath = TikTokLoginService.CookieFile;
            _saved = count > 0 && TikTokLoginService.HasValidSession(CookiePath);
            if (_saved && !_closed) await CaptureProfileAsync();
            if (!_closed) StatusText.Text = _saved ? $"已保存 {count} 个 TikTok Cookie。点击“关闭”返回软件。" : "尚未读取到有效的登录会话，请先完成 TikTok 登录后再保存。";
        }
        catch (Exception ex) { if (!_closed) StatusText.Text = "保存 Cookie 失败：" + ex.Message; }
        finally { if (!_closed) SaveButton.IsEnabled = true; }
    }

    private async Task CaptureProfileAsync()
    {
        try
        {
            if (_closed || Browser.CoreWebView2 is not { } core) return;
            const string script = """
                (() => {
                  try {
                    const user = window.__UNIVERSAL_DATA_FOR_REHYDRATION__?.__DEFAULT_SCOPE__?.['webapp.app-context']?.user;
                    if (!user) return '';
                    return JSON.stringify({nickname:user.nickName||user.nickname||'', uniqueId:user.uniqueId||'', avatar:user.avatarUrl||user.avatarUri||user.avatarThumb||''});
                  } catch (_) { return ''; }
                })();
                """;
            var json = await core.ExecuteScriptAsync(script);
            if (_closed) return;
            if (AccountProfileStore.ParseProfile(json) is { } profile) await AccountProfileStore.SaveAsync(profile, CookiePath);
        }
        catch
        {
            // Optional page metadata must not turn a successful cookie capture into a failed login.
        }
    }
    private void Close_Click(object sender, RoutedEventArgs e)
    {
        if (!_saved) { MessageBox.Show(this, "请先完成 TikTok 登录并点击“保存 Cookie”。", "尚未保存", MessageBoxButton.OK, MessageBoxImage.Information); return; }
        DialogResult = true;
    }
}
