using System.Diagnostics;
using System.IO;
using ShortDramaCN;
using ShortDramaCN.Services;

internal static class Program
{
    private static async Task<int> Main(string[] args)
    {
        if (args.Contains("--ignore-config")) return await FakeDownloaderAsync(args);
        var root = Path.Combine(Path.GetTempPath(), "ShortDramaCN-log-checks-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        try
        {
            await CheckAsync(root, "success");
            await CheckAsync(root, "failure");
            await CheckAsync(root, "missing-video");
            await CheckAsync(root, "cancel");
            await CheckAsync(root, "pause");
            await CheckAsync(root, "locked-log");
            Console.WriteLine("PASS: success log cleanup, failed/missing video logs, pause/cancel logs, locked log handling and other-file preservation.");
            return 0;
        }
        finally { Directory.Delete(root, recursive: true); }
    }

    private static async Task CheckAsync(string root, string mode)
    {
        var folder = Path.Combine(root, "tiktok-" + mode);
        Directory.CreateDirectory(folder);
        await File.WriteAllTextAsync(Path.Combine(folder, "test-mode.txt"), mode);
        await File.WriteAllTextAsync(Path.Combine(folder, "unrelated.log"), "keep unrelated log");
        await File.WriteAllTextAsync(Path.Combine(folder, "EP 02.download.log"), "keep other episode log");
        await File.WriteAllTextAsync(Path.Combine(folder, "EP 01.srt"), "keep subtitle");
        await File.WriteAllBytesAsync(Path.Combine(folder, "cover.jpg"), [0xff, 0xd8, 0xff, 0xd9]);
        var job = new DownloadJob
        {
            DramaId = "tiktok-" + mode, DramaName = "Test series", EpisodeId = "abcdefghijk", Number = 1,
            SourceFolder = folder, Description = "Preserved synopsis"
        };
        var settings = new AppSettings
        {
            DownloadFolder = root, YtDlpPath = Path.Combine(AppContext.BaseDirectory, "DownloadLogChecks.exe"),
            MaxConcurrent = 1, MaxSeries = 1
        };
        Require(File.Exists(settings.YtDlpPath), "Fake downloader apphost is missing");
        var store = new SettingsStore(Path.Combine(folder, "settings"));
        var queue = new DownloadQueueService(store);
        var completed = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var ready = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        FileStream? heldLog = null;
        job.PropertyChanged += (_, e) =>
        {
            if (mode == "locked-log" && e.PropertyName == nameof(job.State) && job.State == JobState.Done)
                heldLog = new FileStream(job.LogPath!, FileMode.Open, FileAccess.Read, FileShare.Read);
        };
        queue.JobChanged += (_, changed) =>
        {
            if (changed.Message == "fake-downloader-ready") ready.TrySetResult();
            if (changed.Cancellation is null && changed.State is JobState.Done or JobState.Error or JobState.Canceled or JobState.Paused)
                completed.TrySetResult();
        };
        try
        {
            queue.Start([job], settings);
            if (mode is "cancel" or "pause")
            {
                await ready.Task.WaitAsync(TimeSpan.FromSeconds(20));
                if (mode == "cancel") await queue.CancelAsync(job);
                else await queue.PauseAsync(job);
            }
            await completed.Task.WaitAsync(TimeSpan.FromSeconds(30));
            var log = Path.Combine(folder, "EP 01.download.log");
            if (mode == "success")
            {
                Require(job.State == JobState.Done, "Download failed: " + job.Message);
                Require(!File.Exists(log) && job.LogPath is null, "Successful task retained its download log");
                Require(File.Exists(job.OutputPath) && new FileInfo(job.OutputPath).Length == 4096, "Downloaded video changed");
                Require(File.ReadAllText(Path.Combine(folder, "简介.txt")).Contains("Preserved synopsis"), "Synopsis missing");
            }
            else if (mode == "locked-log")
            {
                Require(job.State == JobState.Done, "Log cleanup failure changed successful download state");
                Require(File.Exists(job.OutputPath), "Log cleanup failure removed video");
                Require(File.Exists(log) && job.LogPath == log, "Locked log reference was lost");
                Require(job.Message.Contains("日志未能自动删除"), "Log cleanup failure was not explained");
            }
            else
            {
                var expected = mode == "cancel" ? JobState.Canceled : mode == "pause" ? JobState.Paused : JobState.Error;
                Require(job.State == expected, $"Expected {expected}, got {job.State}: {job.Message}");
                Require(File.Exists(log) && job.LogPath == log && new FileInfo(log).Length > 0, "Unfinished/error log was deleted");
            }
            Require(File.ReadAllText(Path.Combine(folder, "unrelated.log")) == "keep unrelated log", "Unrelated log changed");
            Require(File.ReadAllText(Path.Combine(folder, "EP 02.download.log")) == "keep other episode log", "Other episode log changed");
            Require(File.ReadAllText(Path.Combine(folder, "EP 01.srt")) == "keep subtitle", "Subtitle changed");
            Require(File.ReadAllBytes(Path.Combine(folder, "cover.jpg")).SequenceEqual(new byte[] { 0xff, 0xd8, 0xff, 0xd9 }), "Cover changed");
            Require(File.Exists(Path.Combine(folder, "_tokdrama.json")), "Series metadata missing");
            Console.WriteLine($"PASS: {mode}");
        }
        finally
        {
            heldLog?.Dispose();
            await queue.StopAsync();
        }
    }

    private static async Task<int> FakeDownloaderAsync(string[] args)
    {
        var template = args[Array.IndexOf(args, "-o") + 1];
        var folder = Path.GetDirectoryName(template)!;
        var mode = File.ReadAllText(Path.Combine(folder, "test-mode.txt"));
        Console.WriteLine("fake-downloader-ready");
        if (mode is "cancel" or "pause") { await Task.Delay(Timeout.Infinite); return 0; }
        Console.Error.WriteLine("Simulated downloader diagnostic");
        if (mode == "failure") return 3;
        if (mode == "missing-video") return 0;
        var output = template.Replace("%(id)s", "abcdefghijk").Replace("%(ext)s", "mp4");
        await File.WriteAllBytesAsync(output, new byte[4096]);
        Console.WriteLine("__QUALITY__720");
        Console.WriteLine("__FILE__" + output);
        return 0;
    }

    private static void Require(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException(message);
    }
}
