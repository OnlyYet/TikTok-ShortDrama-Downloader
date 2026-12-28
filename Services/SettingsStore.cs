using System.Text.Json;
using System.Collections.Concurrent;

namespace ShortDramaCN.Services;

public sealed class SettingsStore(string? root = null)
{
    private static readonly JsonSerializerOptions JsonOptions = new() { WriteIndented = true };
    private static readonly ConcurrentDictionary<string, SemaphoreSlim> WriteLocks = new(StringComparer.OrdinalIgnoreCase);
    public string Root { get; } = root ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "ShortDramaCN");
    public string SettingsPath => Path.Combine(Root, "settings.json");
    public string QueuePath => Path.Combine(Root, "queue.json");
    public string DownloadedDramasPath => Path.Combine(Root, "downloaded-dramas.json");
    private readonly SemaphoreSlim _downloadedDramasGate = new(1, 1);

    public async Task<HashSet<string>> LoadDownloadedDramaIdsAsync()
    {
        if (!File.Exists(DownloadedDramasPath)) return new(StringComparer.Ordinal);
        try
        {
            var rows = JsonSerializer.Deserialize<List<DownloadedDrama>>(await File.ReadAllTextAsync(DownloadedDramasPath)) ?? [];
            return rows.Where(x => !string.IsNullOrWhiteSpace(x.Id)).Select(x => x.Id).ToHashSet(StringComparer.Ordinal);
        }
        catch (JsonException) { return new(StringComparer.Ordinal); }
    }

    public async Task MarkDramaDownloadedAsync(string id, string name)
    {
        if (string.IsNullOrWhiteSpace(id)) return;
        await _downloadedDramasGate.WaitAsync();
        try
        {
            List<DownloadedDrama> rows = [];
            if (File.Exists(DownloadedDramasPath))
            {
                try { rows = JsonSerializer.Deserialize<List<DownloadedDrama>>(await File.ReadAllTextAsync(DownloadedDramasPath)) ?? []; }
                catch (JsonException) { }
            }
            if (rows.Any(x => x.Id == id)) return;
            rows.Add(new(id, name, DateTimeOffset.UtcNow));
            await AtomicWriteAsync(DownloadedDramasPath, JsonSerializer.Serialize(rows, JsonOptions));
        }
        finally { _downloadedDramasGate.Release(); }
    }

    public async Task<AppSettings> LoadSettingsAsync()
    {
        Directory.CreateDirectory(Root);
        if (!File.Exists(SettingsPath)) return new AppSettings();
        try { return JsonSerializer.Deserialize<AppSettings>(await File.ReadAllTextAsync(SettingsPath)) ?? new AppSettings(); }
        catch (JsonException) { return new AppSettings(); }
    }

    public async Task SaveSettingsAsync(AppSettings settings) => await AtomicWriteAsync(SettingsPath, JsonSerializer.Serialize(settings, JsonOptions));

    public async Task<List<DownloadJob>> LoadQueueAsync()
    {
        if (!File.Exists(QueuePath)) return [];
        try
        {
            var rows = JsonSerializer.Deserialize<List<SavedJob>>(await File.ReadAllTextAsync(QueuePath)) ?? [];
            return rows.Where(x => !string.IsNullOrWhiteSpace(x.EpisodeId)).Select(x => new DownloadJob { DramaId = x.DramaId, DramaName = x.DramaName, EpisodeId = x.EpisodeId, Number = x.Number, Quality = x.Quality, Codec = x.Codec, SubtitleLanguages = x.SubtitleLanguages, LogPath = x.LogPath, CoverUrl = x.CoverUrl, Description = x.Description ?? "", State = JobState.Paused, Message = "上次未完成，等待继续", OutputPath = x.OutputPath ?? "", ActualQuality = x.ActualQuality ?? "", Kind = x.Kind, SourceFolder = x.SourceFolder ?? "", ConversionSpeed = x.ConversionSpeed ?? "quality", OverwriteExisting = x.OverwriteExisting, TotalEpisodes = x.TotalEpisodes, Views = x.Views, CreateTime = x.CreateTime, Language = x.Language ?? "" }).ToList();
        }
        catch (JsonException) { return []; }
    }

    public async Task SaveQueueAsync(IEnumerable<DownloadJob> jobs)
    {
        await AtomicWriteAsync(QueuePath, () => JsonSerializer.Serialize(jobs
            .Where(x => x.State is JobState.Queued or JobState.Downloading or JobState.Merging or JobState.Error or JobState.Paused)
            .Select(x => new SavedJob(x.DramaId, x.DramaName, x.EpisodeId, x.Number, x.Quality, x.Codec, x.SubtitleLanguages, x.LogPath, x.CoverUrl, x.Description, x.OutputPath, x.ActualQuality, x.Kind, x.SourceFolder, x.ConversionSpeed, x.OverwriteExisting, x.TotalEpisodes, x.Views, x.CreateTime, x.Language)).ToList(), JsonOptions));
    }

    private static Task AtomicWriteAsync(string path, string content) => AtomicWriteAsync(path, () => content);

    private static async Task AtomicWriteAsync(string path, Func<string> content)
    {
        var gate = WriteLocks.GetOrAdd(Path.GetFullPath(path), _ => new(1, 1));
        await gate.WaitAsync();
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            var temp = path + ".tmp";
            await File.WriteAllTextAsync(temp, content());
            File.Move(temp, path, true);
        }
        finally { gate.Release(); }
    }

    private sealed record SavedJob(string DramaId, string DramaName, string EpisodeId, int Number, string Quality, string Codec, string SubtitleLanguages, string? LogPath, string? CoverUrl = null, string? Description = null, string? OutputPath = null, string? ActualQuality = null, JobKind Kind = JobKind.Episode, string? SourceFolder = null, string? ConversionSpeed = null, bool OverwriteExisting = false, int TotalEpisodes = 0, long Views = 0, long CreateTime = 0, string? Language = null);
    private sealed record DownloadedDrama(string Id, string Name, DateTimeOffset CompletedAt);
}
