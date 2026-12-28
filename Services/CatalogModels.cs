using System.Text.Json;

namespace ShortDramaCN.Services;

public enum CatalogShelf { Trending = 7, NewReleases = 8, Latest = 9, All = 10 }
public sealed record CatalogQuery(CatalogShelf Shelf, string StoreRegion, IReadOnlyList<string> TagIds, int DateType)
{
    public Dictionary<string, string> ToParameters(string cursor) 
    {
        var result = new Dictionary<string, string> { ["count"] = "20", ["cursor"] = string.IsNullOrWhiteSpace(cursor) ? "0" : cursor,
            ["oneColumnMode"] = "true", ["storeRegion"] = StoreRegion, ["themeType"] = ((int)Shelf).ToString() };
        if (Shelf == CatalogShelf.All)
        {
            if (TagIds.Any(x => x != "0")) result["tagIDList"] = string.Join(",", TagIds);
            if (DateType > 0) result["categoryDateType"] = DateType.ToString();
        }
        return result;
    }
}
public sealed record CatalogPage(IReadOnlyList<DramaCard> Dramas, string NextCursor, bool HasMore);
public sealed record CatalogFilter(string Id, string Name, bool IsAll, int DateType);
public sealed record CatalogFilterGroup(string Title, bool IsRelease, IReadOnlyList<CatalogFilter> Options);
public sealed record RegionOption(string Code, string Name)
{
    public override string ToString() => Name;
}

// The shipped client reads cover.urlList and zoomCover, not a scalar cover field.
public static class CatalogJson
{
    public static DramaCard? ParseDrama(JsonElement x)
    {
        var id = ReadString(x, "dramaID", "dramaId", "drama_id", "id");
        if (string.IsNullOrWhiteSpace(id)) return null;
        var author = ReadString(x, "authorName", "author_name") ?? "";
        if (TryProperty(x, out var owner, "author") && TryProperty(owner, out var user, "user"))
            author = ReadString(user, "uniqueId") ?? author;
        return new DramaCard(id, ReadString(x, "dramaName", "title", "name", "drama_name") ?? $"短剧 {id}",
            ReadString(x, "description", "desc") ?? "", PickCover(x), ReadInt(x, "numVideos", "num_videos", "episodeCount", "episode_count"),
            long.TryParse(ReadString(x, "numWatched", "num_watched", "views"), out var views) ? views : 0, author)
        { ThumbUrl = PickThumb(x), FirstEpisodeId = ReadString(x, "firstEpisodeItemID") ?? "", AuthorUid = ReadString(x, "authorUID") ?? "",
            CreateTime = long.TryParse(ReadString(x, "createTime", "create_time"), out var time) ? time : 0, Language = ReadString(x, "language", "lang") ?? "" };
    }

    public static string? PickCover(JsonElement x)
    {
        if (TryProperty(x, out var cover, "cover"))
        {
            if (cover.ValueKind == JsonValueKind.String) return cover.GetString();
            if (TryProperty(cover, out var urls, "urlList", "url_list") && urls.ValueKind == JsonValueKind.Array)
            {
                var list = urls.EnumerateArray().Where(v => v.ValueKind == JsonValueKind.String).Select(v => v.GetString()!).Where(v => !string.IsNullOrWhiteSpace(v)).ToArray();
                if (list.Length > 0) return list.FirstOrDefault(IsJpeg) ?? list[0];
            }
        }
        if (TryProperty(x, out var zoom, "zoomCover") && zoom.ValueKind == JsonValueKind.Object)
        {
            var value = zoom.EnumerateObject().Where(p => int.TryParse(p.Name, out _) && p.Value.ValueKind == JsonValueKind.String)
                .OrderByDescending(p => int.Parse(p.Name)).Select(p => p.Value.GetString()).FirstOrDefault();
            if (!string.IsNullOrWhiteSpace(value)) return value;
        }
        return ReadString(x, "coverUrl", "cover_url", "poster");
    }

    public static string? PickThumb(JsonElement x)
    {
        if (!TryProperty(x, out var zoom, "zoomCover")) return null;
        foreach (var size in new[] { "480", "720", "960", "240" })
            if (ReadString(zoom, size) is { Length: > 0 } url && IsDecodable(url)) return url;
        return null;
    }
    private static bool IsJpeg(string url) => url.Split('?')[0].EndsWith(".jpeg", StringComparison.OrdinalIgnoreCase) || url.Split('?')[0].EndsWith(".jpg", StringComparison.OrdinalIgnoreCase);
    private static bool IsDecodable(string url) => IsJpeg(url) || url.Split('?')[0].EndsWith(".png", StringComparison.OrdinalIgnoreCase);

    public static int EpisodeNumber(JsonElement row, int fallback)
    {
        if (TryProperty(row, out var drama, "dramaInfo") && TryProperty(drama, out var data, "DramaVideoData"))
        { var nested = ReadInt(data, "EpisodeNumber"); if (nested > 0) return nested; }
        var direct = ReadInt(row, "episodeNumber", "episode_number", "number", "index");
        return direct > 0 ? direct : fallback;
    }

    public static CatalogPage ParsePage(JsonElement root)
    {
        ThrowIfError(root);
        var result = new List<DramaCard>();
        if (TryProperty(root, out var rows, "dramaList", "data") && rows.ValueKind == JsonValueKind.Array)
            foreach (var row in rows.EnumerateArray()) if (ParseDrama(row) is { } card) result.Add(card);
        var cursor = ReadString(root, "cursor") ?? "";
        return new(result.DistinctBy(x => x.Id).ToArray(), cursor, ReadBool(root, "hasMore", "has_more") && cursor.Length > 0 && result.Count > 0);
    }

    public static IReadOnlyList<CatalogFilterGroup> ParseFilters(JsonElement root)
    {
        ThrowIfError(root);
        var result = new List<CatalogFilterGroup>();
        if (!TryProperty(root, out var lists, "dramaCategoryLists") || lists.ValueKind != JsonValueKind.Array) throw new InvalidDataException("接口没有返回可用的筛选分类。");
        foreach (var list in lists.EnumerateArray())
        {
            if (!TryProperty(list, out var rows, "dramaCategories") || rows.ValueKind != JsonValueKind.Array) continue;
            var options = new List<CatalogFilter>(); var release = false; var date = 0;
            foreach (var row in rows.EnumerateArray())
            {
                var name = ReadString(row, "name") ?? ""; if (name.Length == 0) continue;
                var type = ReadInt(row, "categoryFilterType");
                if (type == 1) options.Add(new("0", "全部", true, 0));
                else if (type == 3) { release = true; options.Add(new("0", Translate(name), false, ++date)); }
                else if (ReadString(row, "categoryID") is { Length: > 0 } id) options.Add(new(id, Translate(name), false, 0));
            }
            if (options.Count >= 2) result.Add(new(release ? "发布时间" : $"分类 {result.Count + 1}", release, options));
        }
        return result;
    }

    private static string Translate(string name) => name.ToLowerInvariant() switch { "all" => "全部", "romance" => "爱情", "revenge" => "复仇", "comedy" => "喜剧", "drama" => "剧情", "fantasy" => "奇幻", "thriller" => "惊悚", "action" => "动作", "suspense" => "悬疑", "english" => "英语", "chinese" => "中文", "japanese" => "日语", "korean" => "韩语", "spanish" => "西班牙语", "this week" => "本周", "this month" => "本月", "last 7 days" => "近 7 天", "last 30 days" => "近 30 天", _ => name };
    public static void ThrowIfError(JsonElement root) { var code = ReadInt(root, "statusCode", "status_code"); if (code != 0 && code != 10101) throw new InvalidDataException($"TikTok 接口错误 {code}：{ReadString(root, "statusMsg", "status_msg")}"); }
    public static bool TryProperty(JsonElement x, out JsonElement value, params string[] names) { foreach (var n in names) if (x.ValueKind == JsonValueKind.Object && x.TryGetProperty(n, out value)) return true; value = default; return false; }
    public static string? ReadString(JsonElement x, params string[] names) => TryProperty(x, out var v, names) && v.ValueKind is JsonValueKind.String or JsonValueKind.Number ? v.ToString() : null;
    public static int ReadInt(JsonElement x, params string[] names) => int.TryParse(ReadString(x, names), out var n) ? n : 0;
    public static bool ReadBool(JsonElement x, params string[] names) => TryProperty(x, out var v, names) && (v.ValueKind == JsonValueKind.True || v.ValueKind == JsonValueKind.Number && v.TryGetInt32(out var n) && n != 0);
}
