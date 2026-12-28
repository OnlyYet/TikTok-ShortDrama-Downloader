using System.Net;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace ShortDramaCN.Services;

public sealed record DramaPageSnapshot(Uri FinalUri, string Content);

/// <summary>Pure input rules shared by HTTP, WebView and offline contract tests.</summary>
public static class TikTokLinkRules
{
    public static bool IsValidId(string? value) => value is { Length: >= 6 and <= 25 } && value.All(char.IsAsciiDigit);
    public static bool IsAllowedHost(string host) => new[] { "tiktok.com", "tiktokw.us" }.Any(root =>
        host.TrimEnd('.').Equals(root, StringComparison.OrdinalIgnoreCase) || host.TrimEnd('.').EndsWith("." + root, StringComparison.OrdinalIgnoreCase));

    public static Uri? TryParse(string? input)
    {
        if (string.IsNullOrWhiteSpace(input)) return null;
        var text = input.Trim().TrimEnd('.', ',', ')', ']', '}', '"', '\'', '>', '，', '。', '；');
        var http = text.IndexOf("http", StringComparison.OrdinalIgnoreCase);
        if (http > 0 && (text[http..].StartsWith("http://", StringComparison.OrdinalIgnoreCase) || text[http..].StartsWith("https://", StringComparison.OrdinalIgnoreCase))) text = text[http..];
        if (text.StartsWith("//", StringComparison.Ordinal)) text = "https:" + text;
        else if (!text.Contains("://", StringComparison.Ordinal)) text = "https://" + text;
        if (!Uri.TryCreate(text, UriKind.Absolute, out var uri) || uri.Scheme is not ("http" or "https") || uri.UserInfo.Length > 0 || !uri.IsDefaultPort || !IsAllowedHost(uri.IdnHost)) return null;
        return uri.Scheme == "https" ? uri : new UriBuilder(uri) { Scheme = "https", Port = -1 }.Uri;
    }

    public static string? ExtractDramaId(string input)
    {
        var value = input.Trim();
        if (IsValidId(value)) return value;
        if (TryParse(value) is not { } uri) return null;
        var path = Regex.Match(uri.AbsolutePath, @"/shortdrama/episode/(\d+)(?:/|$)", RegexOptions.IgnoreCase);
        if (path.Success && IsValidId(path.Groups[1].Value)) return path.Groups[1].Value;
        var query = System.Web.HttpUtility.ParseQueryString(uri.Query);
        foreach (var key in new[] { "dramaID", "dramaId", "drama_id" }) if (IsValidId(query[key])) return query[key];
        return null;
    }

    public static bool IsShortLink(Uri uri) => uri.IdnHost.Equals("vm.tiktok.com", StringComparison.OrdinalIgnoreCase) || uri.IdnHost.Equals("vt.tiktok.com", StringComparison.OrdinalIgnoreCase) || uri.AbsolutePath.StartsWith("/t/", StringComparison.OrdinalIgnoreCase);
}

/// <summary>Link expansion policy; every side effect is supplied by a testable transport delegate.</summary>
public sealed class DramaLinkResolver(
    Func<string, CancellationToken, Task<DramaDetail>> resolveDrama,
    Func<string, IReadOnlyDictionary<string, string>, CancellationToken, Task<string>> fetchJson,
    Func<Uri, CancellationToken, Task<DramaPageSnapshot>> readPage)
{
    public async Task<DramaLinkExpansion> ExpandAsync(string input, CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        if (TikTokLinkRules.IsValidId(input.Trim()))
        {
            try { return await ResolveDramaAsync(input.Trim(), ct); }
            catch (Exception ex) when (IsRecoverable(ex, ct)) { }
            return await ResolveVideoAsync(input.Trim(), new Uri("https://www.tiktok.com/@_/video/" + input.Trim()), ct);
        }
        var uri = TikTokLinkRules.TryParse(input) ?? throw new InvalidOperationException("仅支持 TikTok / PineDrama 的链接或 6–25 位数字 ID。");
        return await ExpandUriAsync(uri, 0, ct);
    }

    private async Task<DramaLinkExpansion> ExpandUriAsync(Uri uri, int depth, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        if (depth >= 6) throw new InvalidOperationException("链接跳转次数过多，请使用最终的 TikTok 页面链接。");
        if (TikTokLinkRules.TryParse(uri.AbsoluteUri) is not { } trusted) throw new InvalidOperationException("链接跳转到了不支持的站点。");
        uri = trusted;
        if (TikTokLinkRules.ExtractDramaId(uri.AbsoluteUri) is { } dramaId) return await ResolveDramaAsync(dramaId, ct);
        var video = Regex.Match(uri.AbsolutePath, @"/(?:video|photo)/(\d+)(?:/|$)", RegexOptions.IgnoreCase);
        if (video.Success && TikTokLinkRules.IsValidId(video.Groups[1].Value)) return await ResolveVideoAsync(video.Groups[1].Value, uri, ct);
        var profile = Regex.Match(uri.AbsolutePath, @"^/@([A-Za-z0-9_.\-]+)/?$", RegexOptions.IgnoreCase);
        if (profile.Success && (uri.IdnHost.Equals("tiktok.com", StringComparison.OrdinalIgnoreCase) || uri.IdnHost.EndsWith(".tiktok.com", StringComparison.OrdinalIgnoreCase))) return await ResolveProfileAsync(uri, ct);
        var page = await ReadTrustedPageAsync(uri, ct);
        if (!Uri.Compare(page.FinalUri, uri, UriComponents.AbsoluteUri, UriFormat.SafeUnescaped, StringComparison.OrdinalIgnoreCase).Equals(0)) return await ExpandUriAsync(page.FinalUri, depth + 1, ct);
        if (FindPageId(page.Content, "dramaID", "dramaId", "drama_id") is { } id) return await ResolveDramaAsync(id, ct);
        throw new InvalidOperationException("页面没有返回短剧信息，可能需要登录、链接已失效或该内容不是短剧。");
    }

    private async Task<DramaLinkExpansion> ResolveVideoAsync(string videoId, Uri uri, CancellationToken ct)
    {
        string? dramaId = null;
        try
        {
            var body = await fetchJson("/api/item/detail/", new Dictionary<string, string> { ["aid"] = "1988", ["itemId"] = videoId }, ct);
            dramaId = FindPageId(body, "dramaID", "dramaId", "drama_id");
        }
        catch (Exception ex) when (IsRecoverable(ex, ct)) { }
        if (dramaId is null)
        {
            var page = await ReadTrustedPageAsync(uri, ct);
            dramaId = TikTokLinkRules.ExtractDramaId(page.FinalUri.AbsoluteUri) ?? FindPageId(page.Content, "dramaID", "dramaId", "drama_id");
        }
        if (dramaId is null) throw new InvalidOperationException("未找到此视频所属的短剧，请确认视频属于短剧并检查登录会话。");
        return await ResolveDramaAsync(dramaId, ct);
    }

    private async Task<DramaLinkExpansion> ResolveDramaAsync(string dramaId, CancellationToken ct)
    {
        var detail = await resolveDrama(dramaId, ct);
        return new([detail.Drama]) { Detail = detail };
    }

    private async Task<DramaLinkExpansion> ResolveProfileAsync(Uri uri, CancellationToken ct)
    {
        var page = await ReadTrustedPageAsync(uri, ct);
        var secUid = FindPageValue(page.Content, ["secUid", "sec_uid"], profile: true);
        if (string.IsNullOrWhiteSpace(secUid)) throw new InvalidOperationException("用户主页没有返回账号标识，可能需要登录或完成网页验证。");
        var result = new List<DramaCard>(); var seen = new HashSet<string>(); var visited = new HashSet<string>(); var cursor = "0";
        for (var number = 0; number < 400; number++)
        {
            ct.ThrowIfCancellationRequested();
            if (!visited.Add(cursor)) break;
            var body = await fetchJson("/api/drama/user/drama_list/", new Dictionary<string, string>
            {
                ["aid"] = "1180", ["count"] = "20", ["coverFormat"] = "2", ["from_page"] = "user", ["secUid"] = secUid, ["cursor"] = cursor
            }, ct);
            using var doc = JsonDocument.Parse(body); CatalogJson.ThrowIfError(doc.RootElement);
            if (!CatalogJson.TryProperty(doc.RootElement, out var rows, "dramaList") || rows.ValueKind != JsonValueKind.Array) throw new InvalidDataException("用户主页接口没有返回短剧列表。");
            foreach (var row in rows.EnumerateArray()) if (CatalogJson.ParseDrama(row) is { } card && seen.Add(card.Id)) result.Add(card);
            var next = CatalogJson.ReadString(doc.RootElement, "cursor");
            var hasMore = !CatalogJson.TryProperty(doc.RootElement, out _, "hasMore", "has_more") || CatalogJson.ReadBool(doc.RootElement, "hasMore", "has_more");
            if (rows.GetArrayLength() == 0 || !hasMore || string.IsNullOrEmpty(next) || next == cursor || visited.Contains(next)) return new(result, true);
            cursor = next;
            await Task.Delay(250, ct);
        }
        throw new InvalidDataException("主页短剧列表超过分页限制，未能完整扫描。请改用具体短剧链接。");
    }

    private async Task<DramaPageSnapshot> ReadTrustedPageAsync(Uri uri, CancellationToken ct)
    {
        var result = await readPage(uri, ct);
        if (TikTokLinkRules.TryParse(result.FinalUri.AbsoluteUri) is null) throw new InvalidOperationException("链接跳转到了不支持的站点。");
        return result;
    }

    private static bool IsRecoverable(Exception ex, CancellationToken ct) => !ct.IsCancellationRequested && ex is (HttpRequestException or InvalidDataException or InvalidOperationException or JsonException or TaskCanceledException);
    private static string? FindPageId(string body, params string[] keys)
    {
        var value = FindPageValue(body, keys);
        return TikTokLinkRules.IsValidId(value) ? value : null;
    }

    public static string? FindPageValue(string body, string[] keys, bool profile = false)
    {
        try
        {
            using var doc = ReadDocument(body);
            if (doc is null) return null;
            var scope = doc.RootElement;
            if (CatalogJson.TryProperty(scope, out var inner, "__DEFAULT_SCOPE__")) scope = inner;
            if (profile)
            {
                if (CatalogJson.TryProperty(scope, out var userScope, "webapp.user-detail")) scope = userScope;
                if (!CatalogJson.TryProperty(scope, out var info, "userInfo") || !CatalogJson.TryProperty(info, out var user, "user")) return null;
                foreach (var key in keys) if (CatalogJson.ReadString(user, key) is { Length: > 0 } value && value != "0") return value;
                return null;
            }
            if (CatalogJson.TryProperty(scope, out var preferred, "webapp.video-detail") && FindDeep(preferred, keys) is { } first) return first;
            return FindDeep(scope, keys);
        }
        catch (JsonException) { return null; }
    }

    private static JsonDocument? ReadDocument(string body)
    {
        var trimmed = body.AsSpan().TrimStart();
        if (trimmed.StartsWith("{".AsSpan()) || trimmed.StartsWith("[".AsSpan())) return JsonDocument.Parse(body);
        var hydration = Regex.Match(body, "<script\\b[^>]*\\bid=[\"'](?:__UNIVERSAL_DATA_FOR_REHYDRATION__|SIGI_STATE)[\"'][^>]*>(.*?)</script>", RegexOptions.IgnoreCase | RegexOptions.Singleline);
        return hydration.Success ? JsonDocument.Parse(WebUtility.HtmlDecode(hydration.Groups[1].Value)) : null;
    }

    private static string? FindDeep(JsonElement element, string[] keys, int depth = 0)
    {
        if (depth > 16) return null;
        if (element.ValueKind == JsonValueKind.Object)
        {
            foreach (var key in keys) if (CatalogJson.ReadString(element, key) is { Length: > 0 } value && value != "0") return value;
            foreach (var property in element.EnumerateObject()) if (FindDeep(property.Value, keys, depth + 1) is { } value) return value;
        }
        else if (element.ValueKind == JsonValueKind.Array) foreach (var item in element.EnumerateArray()) if (FindDeep(item, keys, depth + 1) is { } value) return value;
        return null;
    }
}
