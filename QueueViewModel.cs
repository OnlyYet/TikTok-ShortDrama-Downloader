using System.Collections.ObjectModel;
using System.Collections.Specialized;
using System.ComponentModel;
using System.Diagnostics;
using System.Windows;
using System.Windows.Threading;
using ShortDramaCN.Services;

namespace ShortDramaCN;

public sealed class QueueGroupViewModel(string dramaId) : INotifyPropertyChanged, IDisposable
{
    private readonly Dispatcher? _dispatcher = Application.Current?.Dispatcher;
    public string DramaId { get; } = dramaId;
    public ObservableCollection<DownloadJob> Jobs { get; } = [];
    public string Name => Jobs.FirstOrDefault()?.DramaName ?? "";
    public string CoverUrl => Jobs.Select(j => j.CoverUrl).FirstOrDefault(s => !string.IsNullOrWhiteSpace(s)) ?? "";
    public int Completed => Jobs.Count(j => j.State == JobState.Done);
    public int Total => Jobs.Count;
    public double Progress => Total == 0 ? 0 : Jobs.Average(j => j.State == JobState.Done ? 100 : Math.Clamp(j.Progress, 0, 100));
    public bool IsDone => Total > 0 && Completed == Total;
    public bool CanCancel => Jobs.Any(j => j.State is JobState.Queued or JobState.Downloading or JobState.Merging or JobState.Paused);
    public bool CanRetry => Jobs.Any(j => j.State == JobState.Error) && !Jobs.Any(j => j.State is JobState.Downloading or JobState.Merging or JobState.Canceled);
    public string QualitySummary
    {
        get
        {
            var qualities = Jobs.Select(j => j.ActualQuality).Where(q => !string.IsNullOrWhiteSpace(q)).Distinct()
                .OrderBy(q => int.TryParse(q.TrimEnd('p'), out var height) ? height : 0).ToArray();
            if (qualities.Length == 0) return "";
            var range = qualities.Length == 1 ? qualities[0] : $"{qualities[0]}–{qualities[^1]}";
            var requested = Jobs.FirstOrDefault()?.Quality ?? "";
            return requested.Length == 0 || requested == "best" || qualities.Contains(requested) ? range : $"{range}（{requested} 未提供）";
        }
    }
    public string MetaLine => (Jobs.All(j => j.Kind != JobKind.Episode) ? string.Join(" / ", Jobs.Select(j => j.OperationLabel).Distinct()) : $"{Completed} / {Total} 集") + $" · {Progress:0}%" + (QualitySummary.Length > 0 ? " · " + QualitySummary : "");
    public string StateText => Jobs.FirstOrDefault(j => j.State == JobState.Merging) is { } merging ? merging.StateText
        : Jobs.Any(j => j.State == JobState.Downloading) ? "下载中" : IsDone ? "已完成"
        : Jobs.Any(j => j.State == JobState.Paused) ? "等待恢复"
        : Jobs.Any(j => j.State == JobState.Queued) ? "排队中"
        : Jobs.Any(j => j.State == JobState.Canceled) ? "已取消" : "失败";
    public string StateColor => (ThemeService.IsDark, StateText) switch { (true, "已完成") => "#6DE1B5", (false, "已完成") => "#087D56", (true, "失败") => "#FF7887", (false, "失败") => "#BC243A", (true, "下载中" or "合并中" or "转码中") => "#FF75A1", (false, "下载中" or "合并中" or "转码中") => "#BC285D", (false, _) => "#626574", _ => "#B6B6C0" };
    public string ActivityText => string.Join(" · ", Jobs.Where(j => j.State is JobState.Downloading or JobState.Merging)
        .Select(j => $"{j.OperationLabel} {j.Speed}" + (string.IsNullOrWhiteSpace(j.Eta) ? "" : $" 剩余 {j.Eta}")).Take(2));
    public void Add(DownloadJob job) { Jobs.Add(job); job.PropertyChanged += JobChanged; Refresh(); }
    public void Remove(DownloadJob job) { job.PropertyChanged -= JobChanged; Jobs.Remove(job); Refresh(); }
    private void JobChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (_dispatcher is not null && !_dispatcher.CheckAccess())
        { if (!_dispatcher.HasShutdownStarted) _dispatcher.BeginInvoke(DispatcherPriority.DataBind, new Action(Refresh)); }
        else Refresh();
    }
    public void Refresh() => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(null));
    public event PropertyChangedEventHandler? PropertyChanged;
    public void Dispose() { foreach (var job in Jobs) job.PropertyChanged -= JobChanged; }
}

public sealed partial class MainViewModel
{
    private bool _queueBusy;
    private readonly HashSet<DownloadJob> _observedQueueJobs = [];
    private Task? _shutdownTask;
    private string _queueToolsMessage = "";
    public ObservableCollection<QueueGroupViewModel> QueueGroups { get; } = [];
    public bool QueueBusy { get => _queueBusy; private set { _queueBusy = value; OnChanged(); OnChanged(nameof(QueueCanAct)); } }
    public bool QueueCanAct => !QueueBusy && !SessionChanging;
    public bool QueueEmpty => QueueGroups.Count == 0;
    public bool HasRecoveredQueue => Jobs.Any(j => j.State == JobState.Paused);
    public string RecoverySummary => $"有 {Jobs.Count(j => j.State == JobState.Paused)} 集、{Jobs.Where(j => j.State == JobState.Paused).Select(j => j.DramaId).Distinct().Count()} 部短剧尚未完成，是否继续下载？";
    public string QueueSummary => $"{QueueGroups.Count} 部短剧";
    public string QueueToolsMessage => _queueToolsMessage;
    public bool QueueToolsMissing => !string.IsNullOrEmpty(_queueToolsMessage);
    private void QueueJobsChanged(object? sender, NotifyCollectionChangedEventArgs e)
    {
        if (e.Action == NotifyCollectionChangedAction.Reset)
        {
            foreach (var job in _observedQueueJobs) job.PropertyChanged -= QueueJobChanged;
            _observedQueueJobs.Clear();
            foreach (var group in QueueGroups) group.Dispose(); QueueGroups.Clear();
        }
        if (e.OldItems is not null) foreach (DownloadJob job in e.OldItems)
        {
            job.PropertyChanged -= QueueJobChanged;
            _observedQueueJobs.Remove(job);
            var group = QueueGroups.FirstOrDefault(g => g.DramaId == job.DramaId);
            group?.Remove(job);
            if (group?.Total == 0) { group.Dispose(); QueueGroups.Remove(group); }
        }
        if (e.NewItems is not null) foreach (DownloadJob job in e.NewItems)
        {
            var group = QueueGroups.FirstOrDefault(g => g.DramaId == job.DramaId);
            if (group is null) { group = new(job.DramaId); QueueGroups.Add(group); }
            group.Add(job); job.PropertyChanged += QueueJobChanged; _observedQueueJobs.Add(job);
        }
        RefreshQueueState();
    }
    private void QueueJobChanged(object? sender, PropertyChangedEventArgs e)
    { if (e.PropertyName == nameof(DownloadJob.State)) RefreshQueueOnDispatcher(); }
    private void RefreshQueueOnDispatcher()
    {
        var dispatcher = Application.Current?.Dispatcher;
        if (dispatcher is not null && !dispatcher.CheckAccess())
        { if (!dispatcher.HasShutdownStarted) dispatcher.BeginInvoke(new Action(RefreshQueueState)); }
        else RefreshQueueState();
    }
    private void RefreshQueueState()
    {
        foreach (var property in new[] { nameof(QueueCount), nameof(QueueSummary), nameof(QueueEmpty), nameof(HasRecoveredQueue), nameof(RecoverySummary) }) OnChanged(property);
    }
    public void RefreshQueueTools()
    {
        var check = EnvironmentService.Check(_settings);
        var missing = new List<string>();
        if (!check.YtDlpReady) missing.Add("yt-dlp");
        if (!check.FfmpegReady) missing.Add("FFmpeg");
        _queueToolsMessage = missing.Count == 0 ? "" : "下载工具未就绪：" + string.Join("、", missing) + "。请在设置中选择工具路径。";
        OnChanged(nameof(QueueToolsMessage)); OnChanged(nameof(QueueToolsMissing));
    }
    public async Task ResumeRecoveredAsync()
    {
        if (!QueueCanAct) return; QueueBusy = true;
        try
        {
            foreach (var job in Jobs.Where(j => j.State == JobState.Paused).ToArray())
            { if (_queue is not null) await _queue.ResumeAsync(job); else { job.State = JobState.Queued; job.Message = "等待中"; } }
            await SaveQueueStateAsync(); Status = "已继续上次未完成任务。";
        }
        finally { QueueBusy = false; }
    }
    public async Task DiscardRecoveredAsync()
    {
        if (!QueueCanAct) return; QueueBusy = true;
        try
        {
            foreach (var job in Jobs.Where(j => j.State == JobState.Paused).ToArray())
            { if (_queue is not null) await _queue.CancelAsync(job); Jobs.Remove(job); }
            await SaveQueueStateAsync(); Status = "已丢弃上次未完成任务，下载文件保留。";
        }
        finally { QueueBusy = false; }
    }
    public async Task CancelGroupAsync(QueueGroupViewModel group)
    {
        if (!QueueCanAct) return; QueueBusy = true;
        try { foreach (var job in group.Jobs.Where(j => j.State is JobState.Queued or JobState.Downloading or JobState.Merging or JobState.Paused).ToArray()) await CancelJobAsync(job); }
        finally { QueueBusy = false; }
    }
    public async Task RetryGroupAsync(QueueGroupViewModel group)
    {
        if (!QueueCanAct || !group.CanRetry) return; QueueBusy = true;
        try { foreach (var job in group.Jobs.Where(j => j.State == JobState.Error).ToArray()) await RetryJobAsync(job); }
        finally { QueueBusy = false; }
    }
    public async Task ClearQueueAsync()
    {
        if (!QueueCanAct) return; QueueBusy = true;
        try
        {
            if (_queue is not null) await _queue.ClearAllAsync();
            foreach (var job in Jobs.ToArray()) Jobs.Remove(job);
            await SaveQueueStateAsync(); Status = "已清空下载队列，下载文件保留。";
        }
        finally { QueueBusy = false; }
    }
    public string? GetQueueGroupFolder(QueueGroupViewModel group)
    {
        var path = group.Jobs.Select(j => j.OutputPath).FirstOrDefault(p => File.Exists(p) || Directory.Exists(p));
        return path is null ? null : Directory.Exists(path) ? path : Path.GetDirectoryName(path);
    }
    public void OpenQueueGroup(QueueGroupViewModel group)
    {
        var folder = GetQueueGroupFolder(group);
        if (folder is null) { Status = "未找到已下载的视频目录。"; return; }
        try { Process.Start(new ProcessStartInfo(folder) { UseShellExecute = true }); }
        catch (Exception ex) { Status = "打开目录失败：" + ex.Message; }
    }
    private Task SaveQueueStateAsync() => _queue is null ? _store.SaveQueueAsync(Jobs.ToArray()) : _queue.SaveAsync();
    public Task ShutdownAsync() => _shutdownTask ??= ShutdownCoreAsync();
    private async Task ShutdownCoreAsync()
    {
        _browseCts?.Cancel();
        _libraryLifetime.Cancel();
        if (_queue is not null) await _queue.StopAsync();
        await FlushSettingsAsync(); await SaveQueueStateAsync(); await _store.SaveSettingsAsync(_settings);
    }
}
