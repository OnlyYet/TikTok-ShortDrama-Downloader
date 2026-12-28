using System.Text.Json;
using Microsoft.Web.WebView2.Wpf;

namespace ShortDramaCN.Services;

public sealed class TikTokWebViewDramaProvider(WebView2 browser) : IDramaProvider, IDramaLinkProvider
{
    private readonly WebView2ApiService _api = new(browser);

    public Task InitializeAsync(CancellationToken ct = default) => _api.InitializeAsync(ct);
    public void SetCookieFile(string? path) => _api.SetCookieFile(path);
    public Task SignOutAsync(CancellationToken ct = default) => _api.SignOutAsync(ct);
    public Task<DramaLinkExpansion> ExpandLinkAsync(string input, CancellationToken cancellationToken = default) =>
        new DramaLinkResolver(ResolveAsync, _api.FetchJsonAsync, _api.ReadPageAsync).ExpandAsync(input, cancellationToken);

    public async Task<IReadOnlyList<DramaCard>> SearchAsync(string keyword, CancellationToken cancellationToken = default)
    {
        var json = await _api.FetchJsonAsync("/api/search/general/full/", new Dictionary<string, string> { ["aid"] = "1988", ["keyword"] = keyword, ["offset"] = "0", ["count"] = "20", ["from_page"] = "search" }, cancellationToken);
        using var doc = Parse(json); var result = new List<DramaCard>();
        if (TryArray(doc.RootElement, out var rows, "data")) foreach (var row in rows.EnumerateArray()) if (TryProp(row, out var item, "item") && TryProp(item, out var info, "dramaInfo")) { var card = ParseDrama(info); if (card is not null) result.Add(card); }
        return result.DistinctBy(x => x.Id).ToArray();
    }

    public async Task<CatalogPage> BrowseAsync(CatalogQuery query, string cursor, CancellationToken cancellationToken = default)
    {
        var json = await _api.FetchJsonAsync("/api/drama/theme/drama_list/", query.ToParameters(cursor), cancellationToken);
        using var doc = Parse(json);
        return CatalogJson.ParsePage(doc.RootElement);
    }

    public async Task<IReadOnlyList<CatalogFilterGroup>> GetFiltersAsync(CancellationToken cancellationToken = default)
    {
        using var doc = Parse(await _api.FetchJsonAsync("/api/drama/filter/category_list/", new Dictionary<string, string>(), cancellationToken));
        return CatalogJson.ParseFilters(doc.RootElement);
    }

    public async Task<IReadOnlyList<DramaCard>> GetRelatedAsync(DramaCard drama, CancellationToken cancellationToken = default)
    {
        var author = drama.AuthorUid;
        if (author.Length == 0)
        {
            using var detail = Parse(await _api.FetchJsonAsync("/api/drama/detail/", new Dictionary<string, string> { ["dramaID"] = drama.Id }, cancellationToken));
            if (TryProp(detail.RootElement, out var info, "dramaInfo")) author = GetString(info, "authorUID") ?? "";
        }
        if (author.Length == 0) return [];
        using var doc = Parse(await _api.FetchJsonAsync("/api/drama/recommend/drama_list/", new Dictionary<string, string> { ["dramaID"] = drama.Id, ["authorUID"] = author }, cancellationToken));
        return CatalogJson.ParsePage(doc.RootElement).Dramas.Where(x => x.Id != drama.Id).ToArray();
    }

    public async Task<DramaDetail> ResolveAsync(string input, CancellationToken cancellationToken = default)
    {
        var id = ExtractDramaId(input); if (string.IsNullOrWhiteSpace(id)) throw new InvalidOperationException("未能识别短剧 ID，请使用短剧详情链接或数字 ID。");
        var card = new DramaCard(id, $"短剧 {id}", "", null, 0, 0);
        try
        {
            var detailJson = await _api.FetchJsonAsync("/api/drama/detail/", new Dictionary<string, string> { ["dramaID"] = id }, cancellationToken);
            using var detail = Parse(detailJson); var info = TryProp(detail.RootElement, out var di, "dramaInfo") ? di : detail.RootElement;
            card = ParseDrama(info) ?? card;
        }
        catch (Exception ex) when (!cancellationToken.IsCancellationRequested && ex is (HttpRequestException or InvalidDataException or JsonException or TaskCanceledException)) { }
        var episodes = new List<EpisodeItem>(); var cursor = 0;
        while (cursor <= 3000)
        {
            var pageJson = await _api.FetchJsonAsync("/api/drama/episode/item_list/", new Dictionary<string, string> { ["dramaID"] = id, ["cursor"] = cursor.ToString(), ["count"] = "48" }, cancellationToken);
            using var page = Parse(pageJson); if (!TryArray(page.RootElement, out var rows, "itemList", "item_list")) break;
            foreach (var row in rows.EnumerateArray())
            {
                if (TryProp(row, out var dramaInfo, "dramaInfo") && ParseDrama(dramaInfo) is { } episodeCard)
                    card = card with { Name = card.Name == $"短剧 {id}" ? episodeCard.Name : card.Name, Description = string.IsNullOrWhiteSpace(card.Description) ? episodeCard.Description : card.Description, CoverUrl = card.CoverUrl ?? episodeCard.CoverUrl };
                var epId = GetString(row, "itemId", "item_id", "id", "videoId", "video_id");
                if (!string.IsNullOrWhiteSpace(epId)) episodes.Add(new EpisodeItem { Id = epId, Number = CatalogJson.EpisodeNumber(row, episodes.Count + 1), Description = GetString(row, "desc", "description") ?? "" });
            }
            cursor += rows.GetArrayLength(); if (rows.GetArrayLength() == 0 || !GetBool(page.RootElement, "hasMore", "has_more")) break;
        }
        if (episodes.Count == 0) throw new InvalidOperationException("当前 WebView2 会话没有返回剧集列表。");
        var result = new DramaDetail { Drama = card with { EpisodeCount = Math.Max(card.EpisodeCount, episodes.Count) } }; foreach (var ep in episodes.DistinctBy(x => x.Id).OrderBy(x => x.Number)) result.Episodes.Add(ep); return result;
    }

    private static JsonDocument Parse(string body) { using var doc = JsonDocument.Parse(body); var clone = JsonDocument.Parse(doc.RootElement.GetRawText()); var code = GetInt(clone.RootElement, "statusCode", "status_code"); if (code is not null && code != 0 && code != 10101) throw new InvalidDataException($"TikTok 接口返回错误码 {code}：{GetString(clone.RootElement, "statusMsg", "status_msg")}"); return clone; }
    private static string? ExtractDramaId(string input) => TikTokLinkRules.ExtractDramaId(input);
    private static DramaCard? ParseDrama(JsonElement x) => CatalogJson.ParseDrama(x);
    private static bool TryArray(JsonElement x, out JsonElement a, params string[] names) { if (TryProp(x, out a, names) && a.ValueKind == JsonValueKind.Array) return true; a = default; return false; }
    private static bool TryProp(JsonElement x, out JsonElement v, params string[] names) { foreach (var n in names) if (x.ValueKind == JsonValueKind.Object && x.TryGetProperty(n, out v)) return true; v = default; return false; }
    private static string? GetString(JsonElement x, params string[] names) { if (!TryProp(x, out var v, names)) return null; return v.ValueKind is JsonValueKind.String or JsonValueKind.Number ? v.ToString() : null; }
    private static int? GetInt(JsonElement x, params string[] names) => int.TryParse(GetString(x, names), out var n) ? n : null;
    private static long? GetLong(JsonElement x, params string[] names) => long.TryParse(GetString(x, names), out var n) ? n : null;
    private static bool GetBool(JsonElement x, params string[] names) => TryProp(x, out var v, names) && (v.ValueKind == JsonValueKind.True || (v.ValueKind == JsonValueKind.Number && v.TryGetInt32(out var n) && n != 0));
}
