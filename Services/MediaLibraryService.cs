using System.ComponentModel;
using System.Globalization;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace ShortDramaCN.Services;

public sealed record LibraryEpisode(int Number, string Id, string Path, long Bytes, bool Healthy)
{
    public string Label => Number == int.MaxValue ? System.IO.Path.GetFileName(Path) : (LocalizationService.IsEnglish ? $"Ep {Number:00}" : $"第 {Number:00} 集");
    public string SizeText => LibraryItem.FormatBytes(Bytes);
    public string StateText => Bytes == 0 ? LocalizationService.T("空文件", "Empty") : Healthy ? SizeText : SizeText + LocalizationService.T(" · 可能未完成", " · May be incomplete");
}

public sealed record LibraryItem(string Name, string Folder, int EpisodeCount, DateTime Updated, long Bytes) : INotifyPropertyChanged
{
    private bool _isSelected;
    public string DramaId { get; init; } = "";
    public string Description { get; init; } = "";
    public string? CoverPath { get; init; }
    public string? CoverUrl { get; init; }
    public int TotalEpisodes { get; init; }
    public long Views { get; init; }
    public long CreateTime { get; init; }
    public string Language { get; init; } = "";
    public IReadOnlyList<LibraryEpisode> Episodes { get; init; } = [];
    public string? MergedPath { get; init; }
    public string? PlayPath { get; init; }
    public int H264Count { get; init; }
    public bool HasMerged => MergedPath is not null;
    public bool HasH264 => H264Count > 0;
    public bool HasCover => !string.IsNullOrWhiteSpace(CoverPath);
    public bool MaybeIncomplete => TotalEpisodes > EpisodeCount;
    public bool IsSelected { get => _isSelected; set { if (_isSelected == value) return; _isSelected = value; PropertyChanged?.Invoke(this, new(nameof(IsSelected))); } }
    public string ProgressText => TotalEpisodes > 0 ? $"{EpisodeCount}/{TotalEpisodes}" : EpisodeCount.ToString();
    public string CardMeta => LocalizationService.IsEnglish ? $"{ProgressText} eps · {FormatBytes(Bytes)}" : $"{ProgressText} 集 · {FormatBytes(Bytes)}";
    public string Summary => LocalizationService.IsEnglish ? $"{CardMeta} · Updated {Updated:yyyy-MM-dd HH:mm}" : $"{CardMeta} · 更新于 {Updated:yyyy-MM-dd HH:mm}";
    public string DetailMeta => CardMeta + (Views > 0 ? (LocalizationService.IsEnglish ? $" · {FormatViews(Views)} views" : $" · {FormatViews(Views)}次播放") : "") + (DateText.Length > 0 ? " · " + DateText : "");
    public string DateText { get { try { return CreateTime > 0 ? DateTimeOffset.FromUnixTimeSeconds(CreateTime).LocalDateTime.ToString(LocalizationService.IsEnglish ? "yyyy-MM" : "yyyy年M月") : ""; } catch (ArgumentOutOfRangeException) { return ""; } } }
    public event PropertyChangedEventHandler? PropertyChanged;
    public static string FormatViews(long n) => LocalizationService.IsEnglish
        ? (n >= 1_000_000_000 ? $"{n / 1_000_000_000d:0.#}B" : n >= 1_000_000 ? $"{n / 1_000_000d:0.#}M" : n >= 1_000 ? $"{n / 1_000d:0.#}K" : n.ToString())
        : (n >= 100_000_000 ? $"{n / 100_000_000d:0.#}亿" : n >= 10_000 ? $"{n / 10_000d:0.#}万" : n.ToString());
    public static string FormatBytes(long n)
    {
        var units = new[] { "B", "KB", "MB", "GB", "TB" }; var value = (double)Math.Max(n, 0); var unit = 0;
        while (value >= 1024 && unit < units.Length - 1) { value /= 1024; unit++; }
        return $"{value:0.#} {units[unit]}";
    }
}

public sealed class MediaLibraryService
{
    private const long MinimumHealthyBytes = 262144;
    private static readonly HashSet<string> VideoExt = new(StringComparer.OrdinalIgnoreCase) { ".mp4", ".mkv", ".mov", ".webm", ".m4v", ".ts" };
    private static readonly Regex EpRx = new(@"^(?:EP|E)\s*0*(\d+)\s*(?:-\s*([^\.]+))?", RegexOptions.IgnoreCase | RegexOptions.Compiled);
    private static readonly Regex IntermediateRx = new(@"\.(?:f[^.\s]+|temp|partial|part)\.", RegexOptions.IgnoreCase | RegexOptions.Compiled);

    public static bool IsCompleteTikTokDrama(string folder, string dramaId, int expectedEpisodes)
    {
        if (string.IsNullOrWhiteSpace(dramaId) || expectedEpisodes <= 0) return false;
        try
        {
            var metadataPath = Path.Combine(folder, "_tokdrama.json");
            if (!File.Exists(metadataPath)) return false;
            using var doc = JsonDocument.Parse(File.ReadAllText(metadataPath));
            var metadataId = CatalogJson.ReadString(doc.RootElement, "DramaId", "dramaID", "dramaId");
            var metadataCount = CatalogJson.ReadInt(doc.RootElement, "NumVideos", "TotalEpisodes", "EpisodeCount", "numVideos");
            if (!string.Equals(metadataId, dramaId, StringComparison.Ordinal) || metadataCount < expectedEpisodes) return false;
            var episodes = new MediaLibraryService().ListEpisodeFiles(folder);
            var completeNumbers = episodes.Where(x => x.Healthy && x.Number >= 1 && x.Number <= expectedEpisodes)
                .Select(x => x.Number).Distinct().ToHashSet();
            return completeNumbers.Count == expectedEpisodes;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException or ArgumentException) { return false; }
    }

    public IReadOnlyList<LibraryItem> Scan(string folder)
    {
        var items = new List<LibraryItem>();
        foreach (var dir in SafeDirectories(folder))
        {
            try
            {
                var videos = SafeVideos(dir); if (videos.Length == 0) continue;
                var episodes = ListEpisodeFiles(dir);
                var merged = videos.Where(IsMerged).OrderByDescending(File.GetLastWriteTimeUtc).FirstOrDefault();
                var meta = ReadMetadata(dir); var cover = CoverDownloadService.FindExistingCover(dir);
                if (cover is null)
                {
                    var originalCover = Path.Combine(dir, "_cover.jpg");
                    if (File.Exists(originalCover) && new FileInfo(originalCover).Length > 0) cover = originalCover;
                }
                items.Add(new LibraryItem(meta.Name.Length > 0 ? meta.Name : Path.GetFileName(dir), dir, episodes.Count,
                    videos.Select(File.GetLastWriteTime).DefaultIfEmpty(Directory.GetLastWriteTime(dir)).Max(), videos.Sum(SafeLength))
                {
                    DramaId = meta.DramaId, Description = meta.Description, CoverPath = cover, CoverUrl = meta.CoverUrl,
                    TotalEpisodes = meta.TotalEpisodes > 0 ? meta.TotalEpisodes : episodes.Count,
                    Views = meta.Views, CreateTime = meta.CreateTime, Language = meta.Language, Episodes = episodes,
                    MergedPath = merged, PlayPath = merged ?? episodes.FirstOrDefault()?.Path,
                    H264Count = SafeVideos(Path.Combine(dir, "H264")).Count(f => !IsMerged(f))
                });
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException) { }
        }
        return items.OrderByDescending(x => x.Updated).ToArray();
    }

    public IReadOnlyList<LibraryEpisode> ListEpisodeFiles(string folder)
    {
        var all = SafeFiles(folder);
        return all.Where(IsFinalVideo).Where(f => !IsMerged(f)).Select(file =>
        {
            var match = EpRx.Match(Path.GetFileName(file));
            var number = match.Success && int.TryParse(match.Groups[1].Value, out var n) ? n : int.MaxValue;
            var id = match.Success ? match.Groups[2].Value.Trim() : "";
            var bytes = SafeLength(file);
            var unfinished = number != int.MaxValue && all.Any(f => EpNumber(f) == number &&
                (f.EndsWith(".part", StringComparison.OrdinalIgnoreCase) || f.EndsWith(".ytdl", StringComparison.OrdinalIgnoreCase) || IntermediateRx.IsMatch(Path.GetFileName(f))));
            return new LibraryEpisode(number, id, file, bytes, bytes >= MinimumHealthyBytes && !unfinished);
        }).OrderBy(e => e.Number).ThenBy(e => e.Path, StringComparer.OrdinalIgnoreCase).ToArray();
    }

    public string? GetPreviewFile(LibraryItem item) => SafeVideos(item.Folder).Where(IsMerged).OrderByDescending(File.GetLastWriteTimeUtc).FirstOrDefault()
        ?? ListEpisodeFiles(item.Folder).FirstOrDefault()?.Path;

    public Task<string> MergeAsync(LibraryItem item, string ffmpegPath, CancellationToken ct = default) => MergeAsync(item, ffmpegPath, null, ct);
    public async Task<string> MergeAsync(LibraryItem item, string ffmpegPath, IProgress<string>? log, CancellationToken ct, string? subdir = null, IProgress<double>? pct = null)
    {
        var exe = RequireFfmpeg(ffmpegPath);
        if (subdir is not (null or "H264")) throw new ArgumentException("只能合并原始视频或H264子目录。", nameof(subdir));
        var folder = subdir is null ? item.Folder : Path.Combine(item.Folder, subdir);
        var files = ListEpisodeFiles(folder).Select(e => e.Path).ToArray();
        if (files.Length < 2) throw new InvalidOperationException("至少需要两集视频才能合并。");
        var output = Path.Combine(folder, SafeName(item.Name) + " (merged).mp4");
        var partial = output + "." + Guid.NewGuid().ToString("N") + ".partial";
        var temporary = Path.Combine(Path.GetTempPath(), "ShortDramaCN-merge-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(temporary);
        try
        {
            var sources = new List<(string File, VideoInfo Info)>();
            for (var i = 0; i < files.Length; i++)
            {
                ct.ThrowIfCancellationRequested(); log?.Report($"检查视频 {i + 1}/{files.Length}…");
                sources.Add((files[i], await ProbeAsync(exe, files[i], ct)));
            }
            var target = sources.GroupBy(s => s.Info.Shape).OrderByDescending(g => g.Count()).ThenByDescending(g => g.First().Info.Width * g.First().Info.Height).First().First().Info;
            var copyCodec = target.Codec is "h264" or "hevc"; var anyAudio = sources.Any(s => s.Info.HasAudio);
            var tsFiles = new List<string>(); var normalized = 0;
            for (var i = 0; i < sources.Count; i++)
            {
                ct.ThrowIfCancellationRequested(); var (file, info) = sources[i]; var copy = copyCodec && info.Shape == target.Shape;
                if (!copy) normalized++;
                log?.Report($"准备 {i + 1}/{sources.Count}" + (copy ? "（保留视频编码）…" : "（统一视频规格）…"));
                var path = Path.Combine(temporary, $"{i:0000}.ts");
                var args = new List<string> { "-y", "-hide_banner", "-loglevel", "error", "-i", file };
                if (anyAudio && !info.HasAudio) args.AddRange(["-f", "lavfi", "-i", "anullsrc=r=48000:cl=stereo"]);
                args.AddRange(["-map", "0:v:0"]);
                if (anyAudio) args.AddRange(["-map", info.HasAudio ? "0:a:0" : "1:a:0", "-c:a", "aac", "-b:a", "160k", "-ar", "48000", "-ac", "2"]);
                else args.Add("-an");
                if (copy) args.AddRange(["-c:v", "copy", "-bsf:v", target.Codec == "hevc" ? "hevc_mp4toannexb" : "h264_mp4toannexb"]);
                else
                {
                    var width = Math.Max(2, target.Width & ~1); var height = Math.Max(2, target.Height & ~1);
                    args.AddRange(["-vf", $"scale={width}:{height}:force_original_aspect_ratio=decrease,pad={width}:{height}:(ow-iw)/2:(oh-ih)/2,setsar=1", "-c:v", copyCodec && target.Codec == "hevc" ? "libx265" : "libx264", "-preset", "medium", "-crf", "20", "-pix_fmt", "yuv420p"]);
                    if (target.Fps > 0) args.AddRange(["-r", target.Fps.ToString("0.########", CultureInfo.InvariantCulture)]);
                }
                if (anyAudio && !info.HasAudio) args.AddRange(["-t", info.Duration.ToString("0.######", CultureInfo.InvariantCulture), "-shortest"]);
                args.AddRange(["-f", "mpegts", path]); await RunFfmpegAsync(exe, args, ct); RequireOutput(path);
                tsFiles.Add(path); pct?.Report((i + 1d) / sources.Count * 85);
            }
            var list = Path.Combine(temporary, "concat.txt");
            await File.WriteAllLinesAsync(list, tsFiles.Select(f => "file '" + f.Replace('\\', '/').Replace("'", "'\\''") + "'"), new System.Text.UTF8Encoding(false), ct);
            log?.Report("连接视频并写入MP4…"); pct?.Report(90);
            await RunFfmpegAsync(exe, ["-y", "-hide_banner", "-loglevel", "error", "-f", "concat", "-safe", "0", "-i", list, "-c", "copy", "-movflags", "+faststart", "-f", "mp4", partial], ct);
            RequireOutput(partial); var result = await ProbeAsync(exe, partial, ct); var expected = sources.Sum(s => s.Info.Duration);
            if (expected > 0 && result.Duration < expected * .98) throw new InvalidDataException("合并视频时长明显短于原始剧集总时长，已保留原文件。");
            ct.ThrowIfCancellationRequested(); File.Move(partial, output, true); pct?.Report(100);
            log?.Report($"已合并 {sources.Count} 集" + (normalized > 0 ? $"，其中 {normalized} 集统一了视频规格。" : "，视频轨保留原编码。") + (anyAudio ? "音频统一为AAC；未保留独立字幕轨。" : "未保留独立字幕轨。"));
            return output;
        }
        finally { SafeDelete(partial); SafeDeleteDirectory(temporary); }
    }

    public Task<string> ConvertH264Async(LibraryItem item, string ffmpegPath, CancellationToken ct = default) => ConvertH264Async(item, ffmpegPath, "quality", null, ct);
    public async Task<string> ConvertH264Async(LibraryItem item, string ffmpegPath, string speed, IProgress<string>? log, CancellationToken ct, IProgress<double>? pct = null)
    {
        var exe = RequireFfmpeg(ffmpegPath); var files = ListEpisodeFiles(item.Folder).Select(e => e.Path).ToArray();
        if (files.Length == 0) throw new InvalidOperationException("没有可转换的视频文件。");
        var outputDir = Path.Combine(item.Folder, "H264"); Directory.CreateDirectory(outputDir);
        var preset = speed switch { "fast" => "veryfast", "balanced" => "medium", _ => "slow" };
        var crf = speed switch { "fast" => "23", "balanced" => "21", _ => "19" };
        for (var i = 0; i < files.Length; i++)
        {
            ct.ThrowIfCancellationRequested(); var file = files[i]; var source = await ProbeAsync(exe, file, ct);
            var output = Path.Combine(outputDir, Path.GetFileNameWithoutExtension(file) + ".mp4");
            if (File.Exists(output) && SafeLength(output) > 0)
            {
                try
                {
                    var existing = await ProbeAsync(exe, output, ct);
                    if (existing.Codec == "h264" && (source.Duration <= 0 || existing.Duration >= source.Duration * .98))
                    { log?.Report($"{i + 1}/{files.Length} 已有完整H.264副本，跳过。"); pct?.Report((i + 1d) / files.Length * 100); continue; }
                }
                catch (OperationCanceledException) { throw; }
                catch (InvalidDataException) { }
            }
            var partial = output + "." + Guid.NewGuid().ToString("N") + ".partial";
            try
            {
                var copy = source.Codec == "h264";
                log?.Report($"{i + 1}/{files.Length} " + (copy ? "已为H.264，保留视频编码并写入副本…" : $"使用CPU转换H.264（{speed}）…"));
                var args = new List<string> { "-y", "-hide_banner", "-loglevel", "error", "-i", file, "-map", "0:v:0", "-map", "0:a:0?", "-c:v", copy ? "copy" : "libx264" };
                if (!copy) args.AddRange(["-preset", preset, "-crf", crf, "-pix_fmt", "yuv420p"]);
                args.AddRange(["-c:a", "aac", "-b:a", "128k", "-movflags", "+faststart", "-f", "mp4", partial]);
                await RunFfmpegAsync(exe, args, ct); RequireOutput(partial); var result = await ProbeAsync(exe, partial, ct);
                if (result.Codec != "h264" || source.Duration > 0 && result.Duration < source.Duration * .98) throw new InvalidDataException("转换结果编码或时长校验失败，已保留原文件。");
                ct.ThrowIfCancellationRequested(); File.Move(partial, output, true);
            }
            finally { SafeDelete(partial); }
            pct?.Report((i + 1d) / files.Length * 100);
        }
        log?.Report("H.264副本已保存到H264子目录，原始视频保留。"); return outputDir;
    }

    private sealed record Metadata(string DramaId, string Name, string Description, string? CoverUrl, int TotalEpisodes, long Views, long CreateTime, string Language);
    private static Metadata ReadMetadata(string dir)
    {
        try
        {
            var path = Path.Combine(dir, "_tokdrama.json");
            using var doc = JsonDocument.Parse(File.ReadAllText(path)); var row = doc.RootElement;
            string Text(params string[] names) { foreach (var property in row.EnumerateObject()) if (names.Contains(property.Name, StringComparer.OrdinalIgnoreCase)) return property.Value.ValueKind == JsonValueKind.String ? property.Value.GetString() ?? "" : property.Value.ToString(); return ""; }
            long Number(params string[] names) => long.TryParse(Text(names), out var n) ? n : 0;
            return new(Text("DramaId", "dramaID"), Text("Name", "DramaName"), Text("Description", "Desc"), Text("CoverUrl"), (int)Math.Clamp(Number("NumVideos", "TotalEpisodes", "EpisodeCount"), 0, int.MaxValue), Math.Max(0, Number("NumWatched", "Views")), Number("CreateTime"), Text("Language"));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException or InvalidOperationException) { return new("", "", "", null, 0, 0, 0, ""); }
    }
    private static string[] SafeDirectories(string folder) { try { return Directory.EnumerateDirectories(folder).Where(d => (File.GetAttributes(d) & FileAttributes.ReparsePoint) == 0).ToArray(); } catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException) { return []; } }
    private static string[] SafeFiles(string folder) { try { return Directory.EnumerateFiles(folder).ToArray(); } catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException) { return []; } }
    private static string[] SafeVideos(string folder) => SafeFiles(folder).Where(IsFinalVideo).ToArray();
    private static bool IsFinalVideo(string file) => VideoExt.Contains(Path.GetExtension(file)) && !IntermediateRx.IsMatch(Path.GetFileName(file));
    private static bool IsMerged(string file) => Path.GetFileNameWithoutExtension(file).EndsWith(" (merged)", StringComparison.OrdinalIgnoreCase);
    private static int EpNumber(string file) { var match = EpRx.Match(Path.GetFileName(file)); return match.Success && int.TryParse(match.Groups[1].Value, out var n) ? n : int.MaxValue; }
    private static long SafeLength(string file) { try { return new FileInfo(file).Length; } catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return 0; } }
    private static string SafeName(string name) { var safe = string.Concat(name.Select(c => Path.GetInvalidFileNameChars().Contains(c) ? '_' : c)).Trim().TrimEnd('.'); return safe.Length > 0 ? safe : "短剧"; }
    private static string RequireFfmpeg(string path) { var executable = Directory.Exists(path) ? Path.Combine(path, "ffmpeg.exe") : path; if (!File.Exists(executable)) throw new FileNotFoundException("请先在设置中配置FFmpeg。", executable); return executable; }
    private static void RequireOutput(string path) { if (!File.Exists(path) || new FileInfo(path).Length == 0) throw new InvalidDataException("FFmpeg未生成有效视频文件。"); }
    private static void SafeDelete(string file) { try { if (File.Exists(file)) File.Delete(file); } catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { } }
    private static void SafeDeleteDirectory(string path) { try { if (Directory.Exists(path)) Directory.Delete(path, true); } catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { } }

    private sealed record VideoInfo(string Codec, int Width, int Height, double Fps, double Duration, bool HasAudio) { public string Shape => $"{Codec}:{Width}x{Height}:{Fps:0.###}"; }
    private static async Task<VideoInfo> ProbeAsync(string exe, string file, CancellationToken ct)
    {
        var (_, _, error) = await RunProcessAsync(exe, ["-hide_banner", "-i", file], ct);
        var video = Regex.Match(error, @"Video:\s*(\w+)[^\r\n]*?\b(\d{1,6})x(\d{1,6})\b", RegexOptions.IgnoreCase);
        var duration = Regex.Match(error, @"Duration:\s*(\d+):(\d+):(\d+(?:\.\d+)?)", RegexOptions.IgnoreCase);
        if (!video.Success || !int.TryParse(video.Groups[2].Value, out var width) || !int.TryParse(video.Groups[3].Value, out var height)) throw new InvalidDataException("无法读取视频：" + Path.GetFileName(file) + "。" + Tail(error));
        var seconds = duration.Success ? double.Parse(duration.Groups[1].Value, CultureInfo.InvariantCulture) * 3600 + double.Parse(duration.Groups[2].Value, CultureInfo.InvariantCulture) * 60 + double.Parse(duration.Groups[3].Value, CultureInfo.InvariantCulture) : 0;
        var videoLine = error.Split('\n').FirstOrDefault(line => line.Contains("Video:", StringComparison.OrdinalIgnoreCase)) ?? "";
        var fps = Regex.Match(videoLine, @"([\d.]+)\s*fps", RegexOptions.IgnoreCase);
        return new(video.Groups[1].Value.ToLowerInvariant(), width, height, fps.Success && double.TryParse(fps.Groups[1].Value, CultureInfo.InvariantCulture, out var rate) ? rate : 0, seconds, Regex.IsMatch(error, @"Stream[^\r\n]*Audio:", RegexOptions.IgnoreCase));
    }
    private static async Task RunFfmpegAsync(string exe, IEnumerable<string> args, CancellationToken ct) { var (code, _, error) = await RunProcessAsync(exe, args, ct); if (code != 0) throw new InvalidOperationException($"FFmpeg退出码：{code}。{Tail(error)}"); }
    private static async Task<(int Code, string Output, string Error)> RunProcessAsync(string exe, IEnumerable<string> args, CancellationToken ct)
    {
        var start = new ProcessStartInfo(exe) { UseShellExecute = false, CreateNoWindow = true, RedirectStandardError = true, RedirectStandardOutput = true };
        foreach (var argument in args) start.ArgumentList.Add(argument);
        ct.ThrowIfCancellationRequested(); using var process = Process.Start(start) ?? throw new InvalidOperationException("无法启动FFmpeg。");
        var output = ReadBoundedAsync(process.StandardOutput); var error = ReadBoundedAsync(process.StandardError);
        try { await process.WaitForExitAsync(ct); }
        finally
        {
            if (!process.HasExited) { try { process.Kill(true); } catch (InvalidOperationException) { } }
            await process.WaitForExitAsync(CancellationToken.None); await Task.WhenAll(output, error);
        }
        ct.ThrowIfCancellationRequested(); return (process.ExitCode, await output, await error);
    }
    private static async Task<string> ReadBoundedAsync(StreamReader reader)
    {
        var text = new StringBuilder(); var buffer = new char[4096]; int count;
        while ((count = await reader.ReadAsync(buffer)) > 0) { text.Append(buffer, 0, count); if (text.Length > 128 * 1024) text.Remove(0, text.Length - 64 * 1024); }
        return text.ToString();
    }
    private static string Tail(string text) { var tail = string.Join(" ", text.Split('\n').Select(line => line.Trim()).Where(line => line.Length > 0).TakeLast(3)); return tail.Length <= 600 ? tail : tail[^600..]; }
}
