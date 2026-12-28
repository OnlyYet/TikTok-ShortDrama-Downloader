using System.Net;
using System.Text.Json;

namespace ShortDramaCN.Services;

/// <summary>Provider boundary for the public TikTok short-drama web endpoints.</summary>
public sealed class TikTokDramaProvider : IDramaProvider, IDramaLinkProvider, IDisposable
{
    private readonly HttpClient _http;
    private string? _cookieHeader;
    private const string ApiBase = "https://www.tiktok.com";
    private const string Common = "aid=1988&app_name=tiktok_web&channel=tiktok_web&device_platform=web_pc&language=en&region=US";

    public TikTokDramaProvider(HttpMessageHandler? handler = null)
    {
        _http = new HttpClient(handler ?? new HttpClientHandler { AllowAutoRedirect = false }) { Timeout = TimeSpan.FromSeconds(25) };
        _http.DefaultRequestHeaders.UserAgent.ParseAdd("Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 Chrome/130.0.0.0 Safari/537.36");
        _http.DefaultRequestHeaders.Referrer = new Uri("https://www.tiktok.com/");
        _http.DefaultRequestHeaders.Accept.ParseAdd("application/json, text/plain, */*");
    }

    public void SetCookieFile(string? path)
    {
        _cookieHeader = null;
        if (string.IsNullOrWhiteSpace(path) || !File.Exists(path)) { _http.DefaultRequestHeaders.Remove("Cookie"); return; }
        try
        {
            var pairs = File.ReadLines(path).Select(x => x.StartsWith("#HttpOnly_", StringComparison.Ordinal) ? x[10..] : x)
                .Where(x => !string.IsNullOrWhiteSpace(x) && !x.StartsWith('#')).Select(x => x.Split('\t'))
                .Where(p => p.Length >= 7 && (p[0].TrimStart('.').Equals("tiktok.com", StringComparison.OrdinalIgnoreCase) || p[0].EndsWith(".tiktok.com", StringComparison.OrdinalIgnoreCase))
                    && long.TryParse(p[4], out var expiry) && (expiry == 0 || expiry > DateTimeOffset.UtcNow.ToUnixTimeSeconds()))
                .Select(p => $"{p[5]}={p[6]}");
            _cookieHeader = string.Join("; ", pairs);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException) { }
        _http.DefaultRequestHeaders.Remove("Cookie");
    }

    public async Task<IReadOnlyList<DramaCard>> SearchAsync(string keyword, CancellationToken cancellationToken = default)
    {
        var url = $"{ApiBase}/api/search/general/full/?{Common}&priority_region=US&os=windows&cookie_enabled=true&screen_width=1920&screen_height=1080&browser_language=en-US&browser_platform=Win32&browser_name=Mozilla&browser_version=5.0&browser_online=true&app_language=en&webcast_language=en&tz_name=America%2FNew_York&keyword={Uri.EscapeDataString(keyword)}&offset=0&count=20&from_page=search";
        using var doc = await GetJsonAsync(url, cancellationToken);
        var result = new List<DramaCard>();
        if (TryArray(doc.RootElement, out var data, "data"))
        {
            foreach (var row in data.EnumerateArray())
            {
                if (!TryProperty(row, out var item, "item") || !TryProperty(item, out var info, "dramaInfo")) continue;
                var card = ParseDrama(info);
                if (card is not null) result.Add(card);
            }
        }
        return result.DistinctBy(x => x.Id).ToArray();
    }

    private static string QueryString(IReadOnlyDictionary<string, string> parameters) => string.Join("&", parameters.Select(x => $"{Uri.EscapeDataString(x.Key)}={Uri.EscapeDataString(x.Value)}"));

    public async Task<CatalogPage> BrowseAsync(CatalogQuery query, string cursor, CancellationToken cancellationToken = default)
    {
        var url = $"{ApiBase}/api/drama/theme/drama_list/?{Common}&{QueryString(query.ToParameters(cursor))}";
        using var doc = await GetJsonAsync(url, cancellationToken);
        return CatalogJson.ParsePage(doc.RootElement);
    }

    public async Task<IReadOnlyList<CatalogFilterGroup>> GetFiltersAsync(CancellationToken cancellationToken = default)
    {
        using var doc = await GetJsonAsync($"{ApiBase}/api/drama/filter/category_list/?{Common}", cancellationToken);
        return CatalogJson.ParseFilters(doc.RootElement);
    }

    public async Task<IReadOnlyList<DramaCard>> GetRelatedAsync(DramaCard drama, CancellationToken cancellationToken = default)
    {
        var author = drama.AuthorUid;
        if (author.Length == 0)
        {
            using var detail = await GetJsonAsync($"{ApiBase}/api/drama/detail/?{Common}&dramaID={Uri.EscapeDataString(drama.Id)}", cancellationToken);
            if (TryProperty(detail.RootElement, out var info, "dramaInfo")) author = GetString(info, "authorUID") ?? "";
        }
        if (author.Length == 0) return [];
        using var doc = await GetJsonAsync($"{ApiBase}/api/drama/recommend/drama_list/?{Common}&dramaID={Uri.EscapeDataString(drama.Id)}&authorUID={Uri.EscapeDataString(author)}", cancellationToken);
        return CatalogJson.ParsePage(doc.RootElement).Dramas.Where(x => x.Id != drama.Id).ToArray();
    }

    public async Task<DramaDetail> ResolveAsync(string input, CancellationToken cancellationToken = default)
    {
        var dramaId = ExtractDramaId(input);
        if (string.IsNullOrWhiteSpace(dramaId)) throw new InvalidOperationException("未能从输入中识别短剧 ID。请粘贴短剧详情页链接或短剧 ID。");
        var detailUrl = $"{ApiBase}/api/drama/detail/?dramaID={Uri.EscapeDataString(dramaId)}&{Common}";
        var card = new DramaCard(dramaId, $"短剧 {dramaId}", "", null, 0, 0);
        try
        {
            using var detailDoc = await GetJsonAsync(detailUrl, cancellationToken);
            var info = TryProperty(detailDoc.RootElement, out var di, "dramaInfo") ? di : detailDoc.RootElement;
            card = ParseDrama(info) ?? card;
        }
        catch (Exception ex) when (!cancellationToken.IsCancellationRequested && ex is (HttpRequestException or InvalidDataException or JsonException or TaskCanceledException)) { }
        var episodes = new List<EpisodeItem>();
        var cursor = 0;
        var hasMore = true;
        while (hasMore && cursor <= 3000 && episodes.Count < 3000)
        {
            var pageUrl = $"{ApiBase}/api/drama/episode/item_list/?dramaID={Uri.EscapeDataString(dramaId)}&cursor={cursor}&count=48&{Common}";
            using var page = await GetJsonAsync(pageUrl, cancellationToken);
            var root = page.RootElement;
            if (!TryArray(root, out var items, "itemList", "item_list")) break;
            var added = 0;
            foreach (var ep in items.EnumerateArray())
            {
                if (TryProperty(ep, out var dramaInfo, "dramaInfo") && ParseDrama(dramaInfo) is { } episodeCard)
                    card = card with { Name = card.Name == $"短剧 {dramaId}" ? episodeCard.Name : card.Name, Description = string.IsNullOrWhiteSpace(card.Description) ? episodeCard.Description : card.Description, CoverUrl = card.CoverUrl ?? episodeCard.CoverUrl };
                var id = GetString(ep, "itemId", "item_id", "id", "videoId", "video_id");
                if (string.IsNullOrWhiteSpace(id)) continue;
                var num = CatalogJson.EpisodeNumber(ep, episodes.Count + 1);
                episodes.Add(new EpisodeItem { Id = id, Number = num, Description = GetString(ep, "desc", "description") ?? "" }); added++;
            }
            cursor += items.GetArrayLength();
            hasMore = GetBool(root, "hasMore", "has_more") && added > 0;
            if (items.GetArrayLength() == 0) break;
        }
        if (episodes.Count == 0) throw new InvalidOperationException("接口未返回剧集。链接可能无效，或 TikTok 页面/API 结构已变化。");
        return new DramaDetail { Drama = card with { EpisodeCount = Math.Max(card.EpisodeCount, episodes.Count) }, Episodes = { } }.WithEpisodes(episodes.DistinctBy(x => x.Id).OrderBy(x => x.Number));
    }

    private async Task<JsonDocument> GetJsonAsync(string url, CancellationToken ct)
    {
        using var request = NewTrustedRequest(new Uri(url));
        using var response = await _http.SendAsync(request, ct);
        var body = await response.Content.ReadAsStringAsync(ct);
        if (!response.IsSuccessStatusCode) throw new HttpRequestException($"TikTok 返回 HTTP {(int)response.StatusCode} {response.ReasonPhrase}。", null, response.StatusCode);
        try
        {
            var doc = JsonDocument.Parse(body);
            try { CatalogJson.ThrowIfError(doc.RootElement); return doc; }
            catch { doc.Dispose(); throw; }
        }
        catch (JsonException ex) { throw new InvalidDataException("TikTok 响应不是预期 JSON；可能需要登录 Cookie 或接口已调整。", ex); }
    }

    private static DramaCard? ParseDrama(JsonElement x)
    {
        return CatalogJson.ParseDrama(x);
    }

    private static string? ExtractDramaId(string input) => TikTokLinkRules.ExtractDramaId(input);

    public Task<DramaLinkExpansion> ExpandLinkAsync(string input, CancellationToken cancellationToken = default) =>
        new DramaLinkResolver(ResolveAsync, FetchLinkJsonAsync, ReadLinkPageAsync).ExpandAsync(input, cancellationToken);

    private async Task<string> FetchLinkJsonAsync(string path, IReadOnlyDictionary<string, string> parameters, CancellationToken ct)
    {
        var query = new Dictionary<string, string> { ["aid"] = "1988", ["app_name"] = "tiktok_web", ["channel"] = "tiktok_web", ["device_platform"] = "web_pc", ["language"] = "en", ["region"] = "US" };
        foreach (var pair in parameters) query[pair.Key] = pair.Value;
        using var doc = await GetJsonAsync(ApiBase + path + "?" + QueryString(query), ct);
        return doc.RootElement.GetRawText();
    }

    private HttpRequestMessage NewTrustedRequest(Uri uri)
    {
        var trusted = TikTokLinkRules.TryParse(uri.AbsoluteUri) ?? throw new InvalidOperationException("拒绝请求非 TikTok / PineDrama 地址。");
        var request = new HttpRequestMessage(HttpMethod.Get, trusted);
        if (!string.IsNullOrWhiteSpace(_cookieHeader) && (trusted.IdnHost.Equals("tiktok.com", StringComparison.OrdinalIgnoreCase) || trusted.IdnHost.EndsWith(".tiktok.com", StringComparison.OrdinalIgnoreCase))) request.Headers.TryAddWithoutValidation("Cookie", _cookieHeader);
        return request;
    }

    private async Task<DramaPageSnapshot> ReadLinkPageAsync(Uri uri, CancellationToken ct)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct); timeout.CancelAfter(TimeSpan.FromSeconds(20));
        for (var hop = 0; hop < 5; hop++)
        {
            uri = TikTokLinkRules.TryParse(uri.AbsoluteUri) ?? throw new InvalidOperationException("链接跳转到了不支持的站点。");
            using var request = NewTrustedRequest(uri);
            request.Headers.Accept.Clear(); request.Headers.Accept.ParseAdd("text/html,application/xhtml+xml,*/*;q=0.8");
            using var response = await _http.SendAsync(request, timeout.Token);
            if ((int)response.StatusCode is >= 300 and < 400 && response.Headers.Location is { } location)
            {
                uri = TikTokLinkRules.TryParse((location.IsAbsoluteUri ? location : new Uri(uri, location)).AbsoluteUri) ?? throw new InvalidOperationException("链接跳转到了不支持的站点。");
                if (TikTokLinkRules.ExtractDramaId(uri.AbsoluteUri) is not null || System.Text.RegularExpressions.Regex.IsMatch(uri.AbsolutePath, @"/(?:video|photo)/\d+(?:/|$)", System.Text.RegularExpressions.RegexOptions.IgnoreCase)) return new(uri, "{}");
                continue;
            }
            response.EnsureSuccessStatusCode();
            return new(uri, await response.Content.ReadAsStringAsync(timeout.Token));
        }
        throw new InvalidOperationException("短链接跳转次数过多，请使用最终页面链接。");
    }

    private static bool TryArray(JsonElement x, out JsonElement a, params string[] names)
    { if (TryProperty(x, out a, names) && a.ValueKind == JsonValueKind.Array) return true; a = default; return false; }
    private static bool TryProperty(JsonElement x, out JsonElement v, params string[] names)
    { foreach (var n in names) if (x.ValueKind == JsonValueKind.Object && x.TryGetProperty(n, out v)) return true; v = default; return false; }
    private static string? GetString(JsonElement x, params string[] names)
    { if (!TryProperty(x, out var v, names)) return null; return v.ValueKind == JsonValueKind.String ? v.GetString() : v.ValueKind is JsonValueKind.Number ? v.ToString() : null; }
    private static int? GetInt(JsonElement x, params string[] names) => int.TryParse(GetString(x, names), out var n) ? n : null;
    private static long? GetLong(JsonElement x, params string[] names) => long.TryParse(GetString(x, names), out var n) ? n : null;
    private static bool GetBool(JsonElement x, params string[] names) => TryProperty(x, out var v, names) && (v.ValueKind == JsonValueKind.True || (v.ValueKind == JsonValueKind.Number && v.TryGetInt32(out var n) && n != 0));
    public void Dispose() => _http.Dispose();
}

internal static class DramaDetailExtensions
{
    public static DramaDetail WithEpisodes(this DramaDetail detail, IEnumerable<EpisodeItem> episodes)
    { foreach (var e in episodes) detail.Episodes.Add(e); return detail; }
}
