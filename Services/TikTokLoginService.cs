using Microsoft.Web.WebView2.Core;

namespace ShortDramaCN.Services;

public static class TikTokLoginService
{
    public static string Root => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "ShortDramaCN", "auth");
    public static string UserDataFolder => GetProfileFolder(Root, "webview2");
    public static string LoginUserDataFolder => GetProfileFolder(Root, "login-webview");
    public static string CookieFile => Path.Combine(Root, "tiktok.cookies.txt");

    public static bool HasValidSession(string? path, DateTimeOffset? now = null)
    {
        if (string.IsNullOrWhiteSpace(path)) return false;
        try
        {
            var timestamp = (now ?? DateTimeOffset.UtcNow).ToUnixTimeSeconds();
            foreach (var source in File.ReadLines(path))
            {
                var line = source.StartsWith("#HttpOnly_", StringComparison.Ordinal) ? source[10..] : source;
                if (string.IsNullOrWhiteSpace(line) || line.StartsWith('#')) continue;
                var fields = line.Split('\t');
                if (fields.Length < 7 || !IsTikTokDomain(fields[0]) || fields[5] is not ("sessionid" or "sessionid_ss") || string.IsNullOrWhiteSpace(fields[6])) continue;
                if (long.TryParse(fields[4], out var expiry) && (expiry == 0 || expiry > timestamp && expiry <= 253402300799L)) return true;
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException) { }
        return false;
    }

    // This is a local cookie check, not a claim that TikTok accepted the session.
    private static bool IsTikTokDomain(string domain)
    {
        var host = domain.TrimStart('.');
        return host.Equals("tiktok.com", StringComparison.OrdinalIgnoreCase) || host.EndsWith(".tiktok.com", StringComparison.OrdinalIgnoreCase);
    }

    public static string GetProfileFolder(string authRoot, string prefix)
    {
        var marker = Path.Combine(authRoot, "profile-generation.txt");
        if (!File.Exists(marker)) return Path.Combine(authRoot, prefix);
        var generation = File.ReadAllText(marker).Trim();
        if (!Guid.TryParseExact(generation, "N", out _)) throw new InvalidDataException("浏览器会话标记损坏，请重新退出登录后再试。");
        return Path.Combine(authRoot, prefix + "-" + generation);
    }

    public static async Task ClearSessionAsync(string? authRoot = null)
    {
        var root = Path.GetFullPath(authRoot ?? Root);
        Directory.CreateDirectory(root);
        if ((File.GetAttributes(root) & FileAttributes.ReparsePoint) != 0) throw new IOException("账号目录为链接，无法清除会话。");
        var marker = Path.Combine(root, "profile-generation.txt");
        var temp = marker + "." + Guid.NewGuid().ToString("N") + ".tmp";
        // Publish a new profile first. A browser process can still be releasing its old profile.
        try
        {
            await File.WriteAllTextAsync(temp, Guid.NewGuid().ToString("N"));
            File.Move(temp, marker, true);
        }
        finally { if (File.Exists(temp)) File.Delete(temp); }
        var cookie = Path.Combine(root, "tiktok.cookies.txt");
        if (File.Exists(cookie)) File.Delete(cookie);
        var profile = Path.Combine(root, "profile.json");
        if (File.Exists(profile)) File.Delete(profile);
    }

    public static async Task<int> SaveCookiesAsync(CoreWebView2CookieManager manager, CancellationToken cancellationToken = default)
    {
        Directory.CreateDirectory(Root);
        var cookies = await manager.GetCookiesAsync("https://www.tiktok.com/");
        var active = cookies.Where(c => IsTikTokDomain(c.Domain)).ToArray();
        if (!active.Any(c => (c.Name is "sessionid" or "sessionid_ss") && !string.IsNullOrWhiteSpace(c.Value) && (c.IsSession || SafeUnixExpiry(c.Expires) > DateTimeOffset.UtcNow.ToUnixTimeSeconds()))) return 0;
        var temp = CookieFile + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            await using (var writer = new StreamWriter(temp, false, new System.Text.UTF8Encoding(false)))
            {
                await writer.WriteLineAsync("# Netscape HTTP Cookie File");
                foreach (var cookie in active)
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    var domain = cookie.Domain;
                    var includeSubdomains = domain.StartsWith(".", StringComparison.Ordinal) ? "TRUE" : "FALSE";
                    var path = string.IsNullOrWhiteSpace(cookie.Path) ? "/" : cookie.Path;
                    var expiry = cookie.IsSession ? 0 : SafeUnixExpiry(cookie.Expires);
                    await writer.WriteLineAsync($"{domain}\t{includeSubdomains}\t{path}\t{(cookie.IsSecure ? "TRUE" : "FALSE")}\t{expiry}\t{cookie.Name}\t{cookie.Value}");
                }
            }
            cancellationToken.ThrowIfCancellationRequested();
            File.Move(temp, CookieFile, true);
        }
        finally { if (File.Exists(temp)) File.Delete(temp); }
        return active.Length;
    }

    private static long SafeUnixExpiry(DateTime? value)
    {
        if (value is { } date && date.Year >= 1970 && date.Year <= 9999)
        {
            try { return new DateTimeOffset(DateTime.SpecifyKind(date, DateTimeKind.Utc)).ToUnixTimeSeconds(); }
            catch (ArgumentException) { }
        }
        return DateTimeOffset.UtcNow.AddDays(30).ToUnixTimeSeconds();
    }
}
