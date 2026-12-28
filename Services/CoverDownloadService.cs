using System.Collections.Concurrent;
using System.Net.Http;

namespace ShortDramaCN.Services;

public sealed class CoverDownloadService(HttpClient? http = null)
{
    private const int MaxCoverBytes = 20 * 1024 * 1024;
    private static readonly HttpClient SharedHttp = new() { Timeout = TimeSpan.FromSeconds(20) };
    private static readonly ConcurrentDictionary<string, SemaphoreSlim> FolderLocks = new(StringComparer.OrdinalIgnoreCase);
    private static readonly string[] Extensions = [".jpg", ".jpeg", ".png", ".webp", ".gif", ".bmp", ".avif"];
    private readonly HttpClient _http = http ?? SharedHttp;

    public static string? FindExistingCover(string folder)
    {
        foreach (var ext in Extensions)
        {
            var path = Path.Combine(folder, "cover" + ext);
            if (File.Exists(path) && new FileInfo(path).Length > 0) return path;
        }
        return null;
    }

    public async Task<string?> SaveAsync(string folder, string? coverUrl, CancellationToken ct = default, Uri? referrer = null)
    {
        var targetFolder = Path.GetFullPath(folder);
        var gate = FolderLocks.GetOrAdd(targetFolder, _ => new(1, 1));
        await gate.WaitAsync(ct);
        try
        {
            if (FindExistingCover(targetFolder) is { } existing) return existing;
            if (string.IsNullOrWhiteSpace(coverUrl)) return null;
            if (!Uri.TryCreate(coverUrl, UriKind.Absolute, out var uri) || uri.Scheme is not ("http" or "https"))
                throw new InvalidDataException("封面地址无效。");

            using var request = new HttpRequestMessage(HttpMethod.Get, uri);
            request.Headers.Referrer = referrer ?? new("https://www.tiktok.com/");
            request.Headers.UserAgent.ParseAdd("Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 Chrome/130.0.0.0 Safari/537.36");
            using var response = await _http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, ct);
            response.EnsureSuccessStatusCode();
            if (response.Content.Headers.ContentLength > MaxCoverBytes) throw new InvalidDataException("封面图片超过大小限制。");
            await using var body = await response.Content.ReadAsStreamAsync(ct);
            using var buffer = new MemoryStream();
            var chunk = new byte[81920]; int read;
            while ((read = await body.ReadAsync(chunk, ct)) > 0)
            {
                if (buffer.Length + read > MaxCoverBytes) throw new InvalidDataException("封面图片超过大小限制。");
                buffer.Write(chunk, 0, read);
            }
            var data = buffer.ToArray();
            var extension = DetectExtension(data) ?? throw new InvalidDataException("封面接口没有返回可识别的图片，可能是地址失效。");
            Directory.CreateDirectory(targetFolder);
            var destination = Path.Combine(targetFolder, "cover" + extension);
            var temporary = Path.Combine(targetFolder, $".cover-{Guid.NewGuid():N}.part");
            try
            {
                await File.WriteAllBytesAsync(temporary, data, ct);
                ct.ThrowIfCancellationRequested();
                File.Move(temporary, destination, overwrite: true);
            }
            finally { if (File.Exists(temporary)) File.Delete(temporary); }
            return destination;
        }
        finally { gate.Release(); }
    }

    private static string? DetectExtension(ReadOnlySpan<byte> bytes)
    {
        if (bytes.Length < 12) return null;
        if (bytes[0] == 0xFF && bytes[1] == 0xD8 && bytes[2] == 0xFF) return ".jpg";
        if (bytes[..8].SequenceEqual(new byte[] { 137, 80, 78, 71, 13, 10, 26, 10 })) return ".png";
        if (bytes[..4].SequenceEqual("RIFF"u8) && bytes.Slice(8, 4).SequenceEqual("WEBP"u8)) return ".webp";
        if (bytes[..6].SequenceEqual("GIF87a"u8) || bytes[..6].SequenceEqual("GIF89a"u8)) return ".gif";
        if (bytes[..2].SequenceEqual("BM"u8)) return ".bmp";
        if (bytes.Length >= 16 && bytes.Slice(4, 4).SequenceEqual("ftyp"u8) &&
            (bytes.Slice(8, 4).SequenceEqual("avif"u8) || bytes.Slice(8, 4).SequenceEqual("avis"u8))) return ".avif";
        return null;
    }
}
