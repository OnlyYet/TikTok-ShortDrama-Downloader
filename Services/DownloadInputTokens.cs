namespace ShortDramaCN.Services;

public static class DownloadInputTokens
{
    private static readonly char[] Separators = ['\r', '\n', '\t', ' ', ',', ';', '，', '；'];

    public static IReadOnlyList<string> Extract(string text) => text.Split(Separators, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
        .Select(x => x.Trim('"', '\'', '<', '>', '(', ')', '[', ']', '{', '}', '。').TrimEnd('.'))
        .SelectMany(x => LooksLikeUrl(x) || TikTokLinkRules.IsValidId(x) ? new[] { x } :
            System.Text.RegularExpressions.Regex.Matches(x, @"(?<![0-9])[0-9]{15,25}(?![0-9])").Select(m => m.Value))
        .Distinct(StringComparer.Ordinal).ToArray();

    public static bool LooksLikeUrl(string text) => text.StartsWith("http://", StringComparison.OrdinalIgnoreCase) || text.StartsWith("https://", StringComparison.OrdinalIgnoreCase) ||
        text.Contains("tiktok.com", StringComparison.OrdinalIgnoreCase) || text.Contains("tiktokw.us", StringComparison.OrdinalIgnoreCase);

    public static bool IsTrustedUrl(string text) => TikTokLinkRules.TryParse(text) is not null;
}
