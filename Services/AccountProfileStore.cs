using System.Security.Cryptography;
using System.Text.Json;

namespace ShortDramaCN.Services;

public sealed record AccountProfile(string Nickname, string UniqueId, string AvatarUrl);

public static class AccountProfileStore
{
    private sealed record SavedAccountProfile(string CookieSha256, AccountProfile Profile);

    public static AccountProfile? ParseProfile(string json)
    {
        try
        {
            using var document = JsonDocument.Parse(json);
            if (document.RootElement.ValueKind == JsonValueKind.String)
            {
                var value = document.RootElement.GetString();
                return string.IsNullOrWhiteSpace(value) ? null : ParseProfileObject(value);
            }
            return ParseProfileElement(document.RootElement);
        }
        catch (Exception ex) when (ex is JsonException or ArgumentException) { return null; }
    }

    private static AccountProfile? ParseProfileObject(string json)
    {
        using var document = JsonDocument.Parse(json);
        return ParseProfileElement(document.RootElement);
    }

    private static AccountProfile? ParseProfileElement(JsonElement user)
    {
        if (user.ValueKind != JsonValueKind.Object) return null;
        static string Read(JsonElement node, params string[] names)
        {
            foreach (var name in names)
                if (node.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String && !string.IsNullOrWhiteSpace(value.GetString())) return value.GetString()!.Trim();
            return "";
        }
        return Normalize(new(Read(user, "nickName", "nickname", "Nickname"), Read(user, "uniqueId", "UniqueId"), Read(user, "avatarUrl", "avatarUri", "avatarThumb", "avatar", "AvatarUrl")));
    }

    private static AccountProfile? Normalize(AccountProfile? profile)
    {
        if (profile is null) return null;
        var name = profile.Nickname?.Trim() ?? "";
        var uniqueId = profile.UniqueId?.Trim() ?? "";
        if (name.Length == 0 && uniqueId.Length == 0) return null;
        var avatar = Uri.TryCreate(profile.AvatarUrl, UriKind.Absolute, out var url) && url.Scheme == Uri.UriSchemeHttps && url.UserInfo.Length == 0 ? url.AbsoluteUri : "";
        return new(name, uniqueId, avatar);
    }

    public static AccountProfile? Load(string cookieFile, string? authRoot = null)
    {
        if (string.IsNullOrWhiteSpace(cookieFile)) return null;
        try
        {
            var path = Path.Combine(authRoot ?? TikTokLoginService.Root, "profile.json");
            if (!File.Exists(path) || !File.Exists(cookieFile)) return null;
            var saved = JsonSerializer.Deserialize<SavedAccountProfile>(File.ReadAllText(path));
            if (saved is null || !string.Equals(saved.CookieSha256, CookieFingerprint(cookieFile), StringComparison.OrdinalIgnoreCase)) return null;
            return Normalize(saved.Profile);
        }
        catch (Exception ex) when (ex is JsonException or IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException) { return null; }
    }

    public static async Task SaveAsync(AccountProfile profile, string cookieFile, string? authRoot = null)
    {
        var normalized = Normalize(profile);
        if (normalized is null) return;
        var saved = new SavedAccountProfile(CookieFingerprint(cookieFile), normalized);
        var root = Path.GetFullPath(authRoot ?? TikTokLoginService.Root);
        Directory.CreateDirectory(root);
        var path = Path.Combine(root, "profile.json");
        var temp = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            await File.WriteAllTextAsync(temp, JsonSerializer.Serialize(saved));
            File.Move(temp, path, true);
        }
        finally { if (File.Exists(temp)) File.Delete(temp); }
    }

    private static string CookieFingerprint(string path)
    {
        using var input = File.OpenRead(path);
        return Convert.ToHexString(SHA256.HashData(input));
    }
}
