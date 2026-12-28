namespace ShortDramaCN;

public static class EpisodeSelection
{
    public static HashSet<int>? ParseRange(string? text)
    {
        if (string.IsNullOrWhiteSpace(text)) return null;
        var numbers = new HashSet<int>();
        foreach (var token in text.Replace('，', ',').Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            var parts = token.Split('-', StringSplitOptions.TrimEntries);
            if (parts.Length > 2 || !int.TryParse(parts[0], out var first) || first < 1 || first > 10000) return null;
            if (parts.Length == 1) { numbers.Add(first); continue; }
            if (!int.TryParse(parts[1], out var last) || last < 1 || last > 10000) return null;
            for (var n = Math.Min(first, last); n <= Math.Max(first, last); n++) numbers.Add(n);
        }
        return numbers.Count > 0 ? numbers : null;
    }
}
