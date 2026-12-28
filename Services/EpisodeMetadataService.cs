using System.Diagnostics;
using System.Text.Json;

namespace ShortDramaCN.Services;

public sealed class SubtitleChoice(string code)
{
    public string Code { get; } = code;
    public bool Selected { get; set; }
}
public sealed record EpisodeMetadata(IReadOnlySet<int> Heights, IReadOnlyList<SubtitleChoice> Subtitles);

public static class EpisodeMetadataService
{
    private static int _activePreviews;
    public static int ActivePreviews => Volatile.Read(ref _activePreviews);
    public static async Task<EpisodeMetadata> InspectAsync(IReadOnlyList<EpisodeItem> episodes, AppSettings settings, CancellationToken ct)
    {
        if (episodes.Count == 0) return new(new HashSet<int>(), []);
        var samples = new[] { episodes[0], episodes[episodes.Count / 2], episodes[^1] }.DistinctBy(x => x.Id).ToArray();
        var results = await Task.WhenAll(samples.Select(async episode =>
        {
            try
            {
                var json = await RunAsync(settings, episode.Id, ["--dump-single-json", "--skip-download"], TimeSpan.FromSeconds(25), ct);
                using var doc = JsonDocument.Parse(json);
                return (Episode: episode.Id, Metadata: ParseMetadata(doc.RootElement), Error: (string?)null);
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested) { throw; }
            catch (Exception ex) { return (Episode: episode.Id, Metadata: new EpisodeMetadata(new HashSet<int>(), []), Error: ex.Message); }
        }));
        ct.ThrowIfCancellationRequested();
        if (results.All(x => x.Error is not null)) throw new InvalidOperationException(results[0].Error);
        if (results[0].Error is not null) throw new InvalidOperationException("首集元数据读取失败：" + results[0].Error);
        return new(results.SelectMany(x => x.Metadata.Heights).ToHashSet(), results[0].Metadata.Subtitles);
    }

    public static EpisodeMetadata ParseMetadata(JsonElement root)
    {
        var heights = new HashSet<int>();
        if (CatalogJson.TryProperty(root, out var formats, "formats") && formats.ValueKind == JsonValueKind.Array)
            foreach (var format in formats.EnumerateArray())
            {
                var height = CatalogJson.ReadInt(format, "height");
                if (height is 540 or 720 or 1080) heights.Add(height);
            }
        var subtitles = new List<SubtitleChoice>();
        if (CatalogJson.TryProperty(root, out var subs, "subtitles") && subs.ValueKind == JsonValueKind.Object)
            foreach (var sub in subs.EnumerateObject()) if (sub.Value.ValueKind == JsonValueKind.Array && sub.Value.GetArrayLength() > 0) subtitles.Add(new(sub.Name));
        return new(heights, subtitles);
    }

    public static async Task<string> DownloadPreviewAsync(string id, AppSettings settings, CancellationToken ct)
    {
        if (!EnvironmentService.Check(settings).CookieReady) throw new InvalidOperationException("请先登录 TikTok 并保存会话。");
        var folder = Path.Combine(Path.GetTempPath(), "ShortDramaCN-preview", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(folder);
        Interlocked.Increment(ref _activePreviews);
        try
        {
            await RunAsync(settings, id, ["-f", "b[height<=540]/b", "-o", Path.Combine(folder, "preview.%(ext)s")], TimeSpan.FromMinutes(2), ct);
            return Directory.GetFiles(folder).FirstOrDefault(x => Path.GetExtension(x) is ".mp4" or ".webm" or ".mkv")
                ?? throw new InvalidDataException("未生成预览视频文件。");
        }
        catch { TryRemovePreview(folder); throw; }
        finally { Interlocked.Decrement(ref _activePreviews); }
    }

    public static void TryRemovePreview(string folder)
    {
        var root = Path.GetFullPath(Path.Combine(Path.GetTempPath(), "ShortDramaCN-preview")) + Path.DirectorySeparatorChar;
        var target = Path.GetFullPath(folder);
        if (target.StartsWith(root, StringComparison.OrdinalIgnoreCase) && Directory.Exists(target))
            try { Directory.Delete(target, true); } catch (IOException) { } catch (UnauthorizedAccessException) { }
    }

    private static async Task<string> RunAsync(AppSettings settings, string id, string[] arguments, TimeSpan timeout, CancellationToken ct)
    {
        if (!File.Exists(settings.YtDlpPath)) throw new FileNotFoundException("请先配置 yt-dlp 下载工具。");
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(ct); deadline.CancelAfter(timeout);
        var start = new ProcessStartInfo(settings.YtDlpPath) { UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true };
        foreach (var arg in new[] { "--ignore-config", "--no-plugin-dirs", "--no-playlist", "--no-warnings", "--socket-timeout", "15", "--retries", "1" }) start.ArgumentList.Add(arg);
        if (File.Exists(settings.CookieFile)) { start.ArgumentList.Add("--cookies"); start.ArgumentList.Add(settings.CookieFile); }
        if (File.Exists(settings.FfmpegPath)) { start.ArgumentList.Add("--ffmpeg-location"); start.ArgumentList.Add(settings.FfmpegPath); }
        foreach (var arg in arguments) start.ArgumentList.Add(arg);
        start.ArgumentList.Add($"https://www.tiktok.com/@_/video/{Uri.EscapeDataString(id)}");
        using var process = new Process { StartInfo = start }; process.Start();
        var stdout = process.StandardOutput.ReadToEndAsync(); var stderr = process.StandardError.ReadToEndAsync();
        try { await process.WaitForExitAsync(deadline.Token); }
        catch (OperationCanceledException)
        {
            try { process.Kill(true); await process.WaitForExitAsync(); } catch (InvalidOperationException) { }
            await Task.WhenAll(stdout, stderr);
            if (ct.IsCancellationRequested) throw;
            throw new TimeoutException("下载工具读取超时，请检查 TikTok 连接。");
        }
        var output = await stdout; var error = await stderr;
        if (process.ExitCode != 0) throw new InvalidOperationException(error.Length > 400 ? error[^400..] : error);
        return output;
    }
}
