using System.Diagnostics;
using System.Text.Json;

namespace ShortDramaCN.Services;

public sealed class DownloadQueueService(SettingsStore store, CoverDownloadService? covers = null)
{
    private readonly CoverDownloadService _covers = covers ?? new();
    internal static readonly SemaphoreSlim MetadataGate = new(1, 1);
    private readonly SemaphoreSlim _signal = new(0);
    private readonly List<Task> _workers = [];
    private readonly List<DownloadJob> _jobs = [];
    private readonly Dictionary<DownloadJob, RunningJob> _running = [];
    private readonly HashSet<DownloadJob> _blocked = [];
    private readonly SemaphoreSlim _operations = new(1, 1);
    private readonly SemaphoreSlim _saveGate = new(1, 1);
    private readonly CancellationTokenSource _shutdown = new();
    private readonly object _gate = new();
    private AppSettings? _settings;
    private bool _started, _stopping, _clearing;
    public event EventHandler<DownloadJob>? JobChanged;
    public event EventHandler<string>? PersistenceFailed;

    private sealed class RunningJob
    {
        public CancellationTokenSource Cancellation { get; } = new();
        public TaskCompletionSource Completion { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public JobState CancelTarget { get; set; } = JobState.Canceled;
    }

    public void Start(IEnumerable<DownloadJob> jobs, AppSettings settings)
    {
        var snapshot = jobs.ToArray();
        lock (_gate)
        {
            if (_started || _stopping) return;
            PinEpisodeFolders(_jobs.Concat(snapshot), settings.DownloadFolder);
            _settings = settings;
            _started = true;
            foreach (var job in snapshot) if (!_jobs.Contains(job)) _jobs.Add(job);
            for (var i = 0; i < 16; i++) _workers.Add(Task.Run(() => WorkerAsync(settings)));
        }
        WakeWorkers();
    }

    public void Enqueue(IEnumerable<DownloadJob> jobs)
    {
        var snapshot = jobs.ToArray();
        lock (_gate)
        {
            if (_stopping) throw new InvalidOperationException("下载队列正在关闭。");
            if (_settings is not null) PinEpisodeFolders(snapshot, _settings.DownloadFolder);
            foreach (var job in snapshot) if (!_jobs.Contains(job)) _jobs.Add(job);
        }
        WakeWorkers();
    }

    public DownloadJob[] Snapshot() { lock (_gate) return _jobs.ToArray(); }
    public void SettingsUpdated() => WakeWorkers();

    public static string ResolveEpisodeFolder(DownloadJob job, string root)
    {
        if (job.Kind != JobKind.Episode) throw new ArgumentException("此目录解析仅适用于剧集下载任务。", nameof(job));
        if (!string.IsNullOrWhiteSpace(job.SourceFolder)) return Path.GetFullPath(job.SourceFolder);
        if (!string.IsNullOrWhiteSpace(job.LogPath))
        {
            try
            {
                var previousFolder = Path.GetDirectoryName(Path.GetFullPath(job.LogPath));
                if (!string.IsNullOrWhiteSpace(previousFolder)) return previousFolder;
            }
            catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException) { }
        }
        var safe = string.Concat(job.DramaName.Select(c => Path.GetInvalidFileNameChars().Contains(c) ? '_' : c)).Trim();
        return Path.GetFullPath(Path.Combine(root, string.IsNullOrWhiteSpace(safe) ? job.DramaId : safe));
    }

    public static void PinEpisodeFolders(IEnumerable<DownloadJob> jobs, string root)
    {
        foreach (var job in jobs)
            if (job.Kind == JobKind.Episode) job.SourceFolder = ResolveEpisodeFolder(job, root);
    }

    public async Task SaveAsync()
    {
        // Capture after taking the save gate, so old snapshots cannot overwrite new state.
        await _saveGate.WaitAsync();
        try { await store.SaveQueueAsync(Snapshot()); }
        finally { _saveGate.Release(); }
    }

    private async Task SaveInBackgroundAsync()
    {
        try { await SaveAsync(); }
        catch (Exception ex) { PersistenceFailed?.Invoke(this, "队列保存失败：" + ex.Message); }
    }

    public void Cancel(DownloadJob job) => _ = CancelAsync(job);
    public Task CancelAsync(DownloadJob job) => ChangeStateAsync(job, JobState.Canceled);
    public Task PauseAsync(DownloadJob job) => ChangeStateAsync(job, JobState.Paused);

    private async Task ChangeStateAsync(DownloadJob job, JobState target)
    {
        await _operations.WaitAsync();
        try { await CancelCoreAsync(job, target); await SaveAsync(); }
        finally { _operations.Release(); }
    }

    private async Task CancelCoreAsync(DownloadJob job, JobState target)
    {
        RunningJob? run;
        lock (_gate)
        {
            if (!_jobs.Contains(job)) return;
            _running.TryGetValue(job, out run);
            if (run is null && job.State is JobState.Done or JobState.Canceled) return;
            _blocked.Add(job);
            if (run is not null) run.CancelTarget = target;
        }
        if (run is not null)
        {
            // Cancellation callbacks may run synchronously; keep them outside the scheduler lock.
            try { run.Cancellation.Cancel(); } catch (ObjectDisposedException) { /* Already finalized. */ }
            await run.Completion.Task;
        }
        else
        {
            job.State = target; job.Message = target == JobState.Paused ? "已暂停，等待继续" : "已取消";
            job.Speed = ""; job.Eta = "";
            JobChanged?.Invoke(this, job);
        }
    }

    public Task RetryAsync(DownloadJob job) => RequeueAsync(job, resume: false);
    public Task ResumeAsync(DownloadJob job) => RequeueAsync(job, resume: true);

    private async Task RequeueAsync(DownloadJob job, bool resume)
    {
        await _operations.WaitAsync();
        try
        {
            RunningJob? previous;
            lock (_gate) _running.TryGetValue(job, out previous);
            if (previous is not null) await previous.Completion.Task;
            lock (_gate)
            {
                if (_stopping || !_jobs.Contains(job)) return;
                if (resume ? job.State != JobState.Paused : job.State is not (JobState.Error or JobState.Canceled)) return;
                _blocked.Add(job);
            }
            job.Progress = 0; job.Speed = ""; job.Eta = ""; job.OutputPath = ""; job.ActualQuality = "";
            job.Message = resume ? "等待继续下载" : "重新排队"; job.State = JobState.Queued;
            lock (_gate) _blocked.Remove(job);
            JobChanged?.Invoke(this, job);
            await SaveAsync(); WakeWorkers();
        }
        finally { _operations.Release(); }
    }

    public async Task ClearFinishedAsync()
    {
        await _operations.WaitAsync();
        try
        {
            lock (_gate)
                foreach (var job in _jobs.Where(x => !_running.ContainsKey(x) && x.State is JobState.Done or JobState.Canceled).ToArray())
                { _jobs.Remove(job); _blocked.Remove(job); }
            await SaveAsync();
        }
        finally { _operations.Release(); }
    }

    public async Task ClearAllAsync()
    {
        await _operations.WaitAsync();
        try
        {
            lock (_gate) _clearing = true;
            await Task.WhenAll(Snapshot().Select(job => CancelCoreAsync(job, JobState.Canceled)));
            lock (_gate) { _jobs.Clear(); _blocked.Clear(); }
            await SaveAsync();
        }
        finally { lock (_gate) _clearing = false; _operations.Release(); WakeWorkers(); }
    }

    public async Task StopAsync()
    {
        await _operations.WaitAsync();
        try
        {
            lock (_gate) _stopping = true;
            _shutdown.Cancel();
            await Task.WhenAll(Snapshot().Where(job => job.State is JobState.Queued or JobState.Downloading or JobState.Merging or JobState.Paused)
                .Select(job => CancelCoreAsync(job, JobState.Paused)));
            await Task.WhenAll(_workers);
            await SaveAsync();
        }
        finally { _operations.Release(); }
    }

    private void WakeWorkers() { if (!_shutdown.IsCancellationRequested) _signal.Release(16); }

    private async Task WorkerAsync(AppSettings settings)
    {
        while (!_shutdown.IsCancellationRequested)
        {
            try { await _signal.WaitAsync(_shutdown.Token); }
            catch (OperationCanceledException) { break; }
            DownloadJob? job; RunningJob run;
            lock (_gate)
            {
                if (_stopping || _clearing) continue;
                var perSeries = _running.Keys.GroupBy(x => x.DramaId).ToDictionary(x => x.Key, x => x.Count());
                var perDramaLimit = Math.Clamp(settings.MaxConcurrent, 1, 8);
                var seriesLimit = Math.Clamp(settings.MaxSeries, 1, 8);
                if (_running.Count >= Math.Min(perDramaLimit * seriesLimit, 16)) continue;
                job = _jobs.FirstOrDefault(x => x.State == JobState.Queued && !_blocked.Contains(x) && !_running.ContainsKey(x)
                    && !_running.Keys.Any(active => active.DramaId == x.DramaId && (x.Kind != JobKind.Episode || active.Kind != JobKind.Episode))
                    && (perSeries.TryGetValue(x.DramaId, out var count) ? count < perDramaLimit : perSeries.Count < seriesLimit));
                if (job is null) continue;
                run = new(); _running.Add(job, run);
            }
            try
            {
                job.Cancellation = run.Cancellation;
                if (!run.Cancellation.IsCancellationRequested)
                { job.State = job.Kind == JobKind.Episode ? JobState.Downloading : JobState.Merging; job.Message = job.Kind == JobKind.Episode ? "正在启动下载…" : "正在启动媒体处理…"; JobChanged?.Invoke(this, job); }
                await SaveInBackgroundAsync();
                await RunJobAsync(job, settings, run.Cancellation.Token);
            }
            finally
            {
                job.Cancellation = null;
                bool canceled;
                lock (_gate) { canceled = run.Cancellation.IsCancellationRequested; _running.Remove(job); }
                try
                {
                    if (canceled)
                    {
                        job.State = run.CancelTarget;
                        job.Message = run.CancelTarget == JobState.Paused ? "已暂停，等待继续" : "已取消";
                        job.Speed = ""; job.Eta = "";
                    }
                    else if (job.Kind == JobKind.Episode && job.State == JobState.Done && !string.IsNullOrWhiteSpace(job.LogPath))
                    {
                        // The downloader and both output readers have finished. Delete only
                        // this successful job's diagnostic file; keep unfinished/error logs.
                        try { File.Delete(job.LogPath); job.LogPath = null; }
                        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                        { job.Message += "（下载已完成，但日志未能自动删除：" + ex.Message + "）"; }
                    }
                    await SaveInBackgroundAsync();
                }
                finally
                {
                    run.Cancellation.Dispose(); run.Completion.TrySetResult();
                    JobChanged?.Invoke(this, job); WakeWorkers();
                }
            }
        }
    }

    // Compatibility entry only; scheduling uses the private list above.
    public IList<DownloadJob>? PendingJobs { get; set; }

    private async Task RunJobAsync(DownloadJob job, AppSettings settings, CancellationToken ct)
    {
        try
        {
            ct.ThrowIfCancellationRequested();
            if (job.Kind != JobKind.Episode) { await RunLibraryJobAsync(job, settings, ct); return; }
            if (string.IsNullOrWhiteSpace(settings.YtDlpPath) || !File.Exists(settings.YtDlpPath)) throw new FileNotFoundException("请先在设置中选择 yt-dlp 可执行文件。", settings.YtDlpPath);
            var folder = ResolveEpisodeFolder(job, settings.DownloadFolder);
            Directory.CreateDirectory(folder);
            var coverUrl = await SaveSeriesMetadataAsync(folder, job, ct);
            var output = Path.Combine(folder, $"EP {job.Number:00} - %(id)s.%(ext)s");
            var logPath = Path.Combine(folder, $"EP {job.Number:00}.download.log");
            job.LogPath = logPath;
            var url = $"https://www.tiktok.com/@_/video/{Uri.EscapeDataString(job.EpisodeId)}";
            await File.WriteAllTextAsync(logPath, $"URL: {url}{Environment.NewLine}");
            if (job.OverwriteExisting) await BackupRepairFilesAsync(folder, job.Number, logPath, ct);
            var psi = new ProcessStartInfo(settings.YtDlpPath) { UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true };
            foreach (var arg in new[] { "--ignore-config", "--no-plugin-dirs", "--no-playlist", "--newline", "--no-color", "--no-warnings", "--continue", "--no-simulate", "--progress", "--retries", "3", "--fragment-retries", "3", "--concurrent-fragments", "8", "--merge-output-format", "mp4", "--print", "before_dl:__QUALITY__%(height)s", "--print", "after_move:__FILE__%(filepath)s", "--progress-template", "download:__PROG__%(progress._percent_str)s|%(progress._speed_str)s|%(progress._eta_str)s", "-o", output }) psi.ArgumentList.Add(arg);
            psi.ArgumentList.Add("-S"); psi.ArgumentList.Add("+res,+br");
            var selector = job.Quality switch { "1080p" => "bv*[height<=1080]+ba/b", "720p" => "bv*[height<=720]+ba/b", "540p" => "bv*[height<=540]+ba/b", _ => "bv*+ba/b" };
            if (job.Codec.Equals("H.264", StringComparison.OrdinalIgnoreCase)) selector = $"bv*[height<={Height(job.Quality)}][vcodec^=avc1]+ba/b";
            if (job.Codec.Equals("HEVC", StringComparison.OrdinalIgnoreCase)) selector = $"bv*[height<={Height(job.Quality)}][vcodec*=hev]+ba/b";
            psi.ArgumentList.Add("-f"); psi.ArgumentList.Add(selector);
            if (job.OverwriteExisting) { psi.ArgumentList.Add("--force-overwrites"); psi.ArgumentList.Add("--no-continue"); }
            if (!string.IsNullOrWhiteSpace(job.SubtitleLanguages)) { psi.ArgumentList.Add("--write-subs"); psi.ArgumentList.Add("--sub-langs"); psi.ArgumentList.Add(job.SubtitleLanguages); psi.ArgumentList.Add("--embed-subs"); }
            if (!string.IsNullOrWhiteSpace(settings.FfmpegPath)) { psi.ArgumentList.Add("--ffmpeg-location"); psi.ArgumentList.Add(settings.FfmpegPath); }
            if (!string.IsNullOrWhiteSpace(settings.CookieFile) && File.Exists(settings.CookieFile)) { psi.ArgumentList.Add("--cookies"); psi.ArgumentList.Add(settings.CookieFile); }
            psi.ArgumentList.Add(url);
            using var process = new Process { StartInfo = psi, EnableRaisingEvents = true };
            using var logGate = new SemaphoreSlim(1, 1);
            ct.ThrowIfCancellationRequested();
            process.Start();
            var stdout = ReadLinesAsync(process.StandardOutput, job, logPath, folder, logGate, ct);
            var stderr = ReadLinesAsync(process.StandardError, job, logPath, folder, logGate, ct);
            try { await process.WaitForExitAsync(ct); }
            finally
            {
                // Retry must wait for process exit and both readers, including after cancellation.
                if (!process.HasExited) { try { process.Kill(true); } catch (InvalidOperationException) { } }
                await process.WaitForExitAsync(CancellationToken.None);
                await Task.WhenAll(stdout, stderr);
            }
            ct.ThrowIfCancellationRequested();
            if (process.ExitCode != 0) throw new InvalidOperationException($"yt-dlp 退出码：{process.ExitCode}。{job.Message} 日志：{logPath}");
            var match = job.OutputPath;
            if (match is null || !IsVideo(match) || !File.Exists(match))
                match = Directory.GetFiles(folder).Where(IsVideo).OrderByDescending(File.GetLastWriteTimeUtc).FirstOrDefault(f => Path.GetFileName(f).StartsWith($"EP {job.Number:00} -", StringComparison.OrdinalIgnoreCase));
            if (match is null || new FileInfo(match).Length < 1024) throw new InvalidDataException("下载命令已结束，但未找到有效视频文件。");
            job.OutputPath = match;
            var warnings = new List<string>();
            try
            {
                job.Message = "视频已下载，正在保存短剧简介…";
                await SaveSeriesDescriptionAsync(folder, ct);
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested) { throw; }
            catch (Exception ex) { warnings.Add("简介保存失败：" + ex.Message); }
            try
            {
                job.Message = "视频已下载，正在保存短剧封面…";
                var cover = await _covers.SaveAsync(folder, coverUrl, ct);
                if (cover is null) warnings.Add("未获得封面地址");
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested) { throw; }
            catch (Exception ex) { warnings.Add("封面保存失败：" + ex.Message); }
            if (warnings.Count > 0) await File.AppendAllTextAsync(logPath, $"{Environment.NewLine}{string.Join(Environment.NewLine, warnings)}{Environment.NewLine}", ct);
            ct.ThrowIfCancellationRequested();
            job.Progress = 100;
            job.Message = Path.GetFileName(match) + (warnings.Count == 0 ? "" : $"（{string.Join("；", warnings)}）"); job.Speed = ""; job.Eta = "";
            job.State = JobState.Done;
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested) { /* Worker applies the requested terminal state. */ }
        catch (Exception ex) { job.State = JobState.Error; job.Message = ex.Message; job.Speed = ""; job.Eta = ""; }
    }

    private static bool IsVideo(string path) => Path.GetExtension(path).ToLowerInvariant() is ".mp4" or ".mkv" or ".webm" or ".mov" or ".m4v" or ".ts";

    private static async Task BackupRepairFilesAsync(string folder, int number, string logPath, CancellationToken ct)
    {
        var candidates = Directory.GetFiles(folder).Where(file =>
        {
            var name = Path.GetFileName(file);
            var match = System.Text.RegularExpressions.Regex.Match(name, @"^(?:EP|E)\s*0*(\d+)(?:\s|[-.])", System.Text.RegularExpressions.RegexOptions.IgnoreCase);
            return match.Success && int.TryParse(match.Groups[1].Value, out var n) && n == number
                && (IsVideo(file) || name.EndsWith(".part", StringComparison.OrdinalIgnoreCase) || name.EndsWith(".ytdl", StringComparison.OrdinalIgnoreCase)
                    || Path.GetExtension(file).ToLowerInvariant() is ".srt" or ".vtt" or ".ass");
        }).ToArray();
        if (candidates.Length == 0) return;
        var backup = Path.Combine(folder, ".repair-backup", DateTime.UtcNow.ToString("yyyyMMdd-HHmmss") + "-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(backup);
        foreach (var file in candidates) { ct.ThrowIfCancellationRequested(); File.Move(file, Path.Combine(backup, Path.GetFileName(file))); }
        await File.AppendAllTextAsync(logPath, $"已将该集旧文件保留在修复备份目录：{backup}{Environment.NewLine}", ct);
    }

    private sealed class InlineProgress<T>(Action<T> report) : IProgress<T> { public void Report(T value) => report(value); }
    private async Task RunLibraryJobAsync(DownloadJob job, AppSettings settings, CancellationToken ct)
    {
        if (!Directory.Exists(job.SourceFolder)) throw new DirectoryNotFoundException("媒体库源目录不存在，无法继续任务。");
        var media = new MediaLibraryService();
        var source = Path.GetFullPath(job.SourceFolder);
        var item = media.Scan(Path.GetDirectoryName(source)!).FirstOrDefault(i => i.Folder.Equals(source, StringComparison.OrdinalIgnoreCase))
            ?? throw new InvalidOperationException("该目录中没有可处理的视频文件。");
        job.LogPath = Path.Combine(source, $"{job.Kind}.media.log");
        await File.WriteAllTextAsync(job.LogPath, $"任务：{job.OperationLabel}{Environment.NewLine}", ct);
        job.State = JobState.Merging; job.Message = $"正在{job.OperationLabel}…"; JobChanged?.Invoke(this, job);
        var logLock = new object();
        var log = new InlineProgress<string>(message =>
        {
            if (ct.IsCancellationRequested) return;
            job.Message = message;
            lock (logLock) File.AppendAllText(job.LogPath, message + Environment.NewLine);
            JobChanged?.Invoke(this, job);
        });
        var progress = new InlineProgress<double>(value => { if (!ct.IsCancellationRequested) { job.Progress = Math.Clamp(value, 0, 100); JobChanged?.Invoke(this, job); } });
        var output = job.Kind == JobKind.Convert
            ? await media.ConvertH264Async(item, settings.FfmpegPath, job.ConversionSpeed, log, ct, progress)
            : await media.MergeAsync(item, settings.FfmpegPath, log, ct, job.Kind == JobKind.MergeH264 ? "H264" : null, progress);
        ct.ThrowIfCancellationRequested();
        job.OutputPath = output; job.Progress = 100; job.Message = $"{job.OperationLabel}完成：{output}"; job.State = JobState.Done;
    }

    private static int Height(string quality) => quality switch { "1080p" => 1080, "720p" => 720, "540p" => 540, _ => 2160 };

    private static async Task<string?> SaveSeriesMetadataAsync(string folder, DownloadJob job, CancellationToken ct)
    {
        await MetadataGate.WaitAsync(ct);
        try
        {
            var path = Path.Combine(folder, "_tokdrama.json"); var coverUrl = job.CoverUrl; var description = job.Description;
            var metadata = new Dictionary<string, object?>();
            var total = job.TotalEpisodes; var views = job.Views; var created = job.CreateTime; var language = job.Language;
            if (File.Exists(path))
            {
                try
                {
                    using var previous = JsonDocument.Parse(await File.ReadAllTextAsync(path, ct));
                    foreach (var property in previous.RootElement.EnumerateObject()) metadata[property.Name] = property.Value.Clone();
                    if (total <= 0) total = CatalogJson.ReadInt(previous.RootElement, "NumVideos", "TotalEpisodes", "numVideos");
                    if (views <= 0 && long.TryParse(CatalogJson.ReadString(previous.RootElement, "NumWatched", "Views", "numWatched"), out var oldViews)) views = oldViews;
                    if (created <= 0 && long.TryParse(CatalogJson.ReadString(previous.RootElement, "CreateTime", "createTime"), out var oldCreated)) created = oldCreated;
                    if (string.IsNullOrWhiteSpace(language)) language = CatalogJson.ReadString(previous.RootElement, "Language", "language") ?? "";
                    if (string.IsNullOrWhiteSpace(coverUrl)) coverUrl = CatalogJson.ReadString(previous.RootElement, "CoverUrl", "coverUrl");
                    if (string.IsNullOrWhiteSpace(description)) description = CatalogJson.ReadString(previous.RootElement, "Description", "description") ?? "";
                }
                catch (JsonException) { }
            }
            var temporary = path + ".tmp";
            try
            {
                metadata["DramaId"] = job.DramaId; metadata["DramaName"] = job.DramaName; metadata["Name"] = job.DramaName;
                metadata["CoverUrl"] = coverUrl; metadata["Description"] = description; metadata["NumVideos"] = total;
                metadata["NumWatched"] = views; metadata["CreateTime"] = created; metadata["Language"] = language; metadata["updated"] = DateTimeOffset.Now;
                await File.WriteAllTextAsync(temporary, JsonSerializer.Serialize(metadata, new JsonSerializerOptions { WriteIndented = true }), ct);
                File.Move(temporary, path, overwrite: true);
            }
            finally { if (File.Exists(temporary)) File.Delete(temporary); }
            return coverUrl;
        }
        finally { MetadataGate.Release(); }
    }

    private static async Task SaveSeriesDescriptionAsync(string folder, CancellationToken ct)
    {
        await MetadataGate.WaitAsync(ct);
        try
        {
            using var metadata = JsonDocument.Parse(await File.ReadAllTextAsync(Path.Combine(folder, "_tokdrama.json"), ct));
            var description = CatalogJson.ReadString(metadata.RootElement, "Description", "description");
            var path = Path.Combine(folder, "简介.txt");
            // Old queue entries must not replace a useful local synopsis with an empty one.
            if (string.IsNullOrWhiteSpace(description) && File.Exists(path) && new FileInfo(path).Length > 0) return;
            var name = CatalogJson.ReadString(metadata.RootElement, "DramaName", "dramaName");
            var id = CatalogJson.ReadString(metadata.RootElement, "DramaId", "dramaId");
            var content = $"剧名：{name}{Environment.NewLine}短剧ID：{id}{Environment.NewLine}{Environment.NewLine}简介：{Environment.NewLine}{(string.IsNullOrWhiteSpace(description) ? "暂无简介（接口未返回）" : description)}{Environment.NewLine}";
            var temporary = path + ".tmp";
            try
            {
                await File.WriteAllTextAsync(temporary, content, new System.Text.UTF8Encoding(true), ct);
                File.Move(temporary, path, overwrite: true);
            }
            finally { if (File.Exists(temporary)) File.Delete(temporary); }
        }
        finally { MetadataGate.Release(); }
    }

    private async Task ReadLinesAsync(StreamReader reader, DownloadJob job, string logPath, string folder, SemaphoreSlim logGate, CancellationToken ct)
    {
        Exception? logError = null;
        while (await reader.ReadLineAsync() is { } line)
        {
            await logGate.WaitAsync();
            try { await File.AppendAllTextAsync(logPath, line + Environment.NewLine); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { logError ??= ex; }
            finally { logGate.Release(); }
            if (ct.IsCancellationRequested) continue;
            if (line.StartsWith("__PROG__", StringComparison.Ordinal))
            {
                var parts = line[8..].Split('|', 3);
                if (parts.Length > 0 && double.TryParse(parts[0].Trim().TrimEnd('%'), System.Globalization.NumberStyles.Any, System.Globalization.CultureInfo.InvariantCulture, out var pct)) job.Progress = Math.Clamp(pct, 0, 100);
                if (parts.Length > 1) job.Speed = parts[1].Trim();
                if (parts.Length > 2) job.Eta = parts[2].Trim();
                job.Message = $"下载中 {job.Progress:0.0}%";
            }
            else if (line.StartsWith("__QUALITY__", StringComparison.Ordinal))
            {
                if (int.TryParse(line[11..].Trim(), out var height) && height > 0) job.ActualQuality = $"{height}p";
            }
            else if (line.StartsWith("__FILE__", StringComparison.Ordinal))
            {
                try
                {
                    var candidate = Path.GetFullPath(line[8..].Trim(), Path.GetFullPath(folder));
                    if (IsVideo(candidate) && Path.GetDirectoryName(candidate)!.Equals(Path.GetFullPath(folder).TrimEnd(Path.DirectorySeparatorChar), StringComparison.OrdinalIgnoreCase)) job.OutputPath = candidate;
                }
                catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException) { job.Message = "下载器返回的文件路径无效。"; }
            }
            else if (line.StartsWith("[Merger]", StringComparison.Ordinal) || line.StartsWith("[VideoRemuxer]", StringComparison.Ordinal) || line.StartsWith("[EmbedSubtitle]", StringComparison.Ordinal))
            {
                job.State = JobState.Merging; job.Message = "正在合并或封装视频…"; job.Speed = ""; job.Eta = "";
            }
            else if (!string.IsNullOrWhiteSpace(line)) job.Message = line.Trim();
            JobChanged?.Invoke(this, job);
        }
        // Drain output even if logging failed, otherwise a full pipe could deadlock the downloader.
        if (logError is not null) throw new IOException("无法写入下载日志：" + logPath, logError);
    }
}
