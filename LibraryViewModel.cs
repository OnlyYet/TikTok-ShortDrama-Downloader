using System.ComponentModel;
using System.Diagnostics;
using ShortDramaCN.Services;

namespace ShortDramaCN;

public sealed partial class MainViewModel
{
    private readonly List<LibraryItem> _scannedLibrary = [];
    private bool _librarySelectMode, _libraryBusy;
    private int _librarySort;
    private readonly CancellationTokenSource _libraryLifetime = new();
    private bool _libraryBatchRepair;
    private string _libraryMessage = "";
    public bool LibrarySelectMode { get => _librarySelectMode; private set { _librarySelectMode = value; NotifyLibraryState(); } }
    public bool LibraryBusy { get => _libraryBusy; private set { _libraryBusy = value; NotifyLibraryState(); } }
    public bool LibraryCanAct => !LibraryBusy && !_libraryBatchRepair && !SessionChanging && _shutdownTask is null;
    public bool LibraryEmpty => LibraryItems.Count == 0;
    public string LibrarySelectLabel => LibrarySelectMode ? LocalizationService.T("完成", "Done") : LocalizationService.T("选择", "Select");
    public string LibrarySortLabel => LocalizationService.T("排序：", "Sort: ") + (_librarySort switch
    {
        0 => LocalizationService.T("最新", "Newest"),
        1 => LocalizationService.T("最旧", "Oldest"),
        2 => LocalizationService.T("播放量", "Views"),
        3 => LocalizationService.T("总集数", "Episodes"),
        _ => LocalizationService.T("名称 A–Z", "Name A–Z")
    });
    public string LibrarySummary => LibraryItems.Count == 0 ? "" : (LocalizationService.IsEnglish
        ? $"{LibraryItems.Count} dramas · {LibraryItems.Sum(i => i.EpisodeCount)} eps · {LibraryItem.FormatBytes(LibraryItems.Sum(i => i.Bytes))}"
        : $"{LibraryItems.Count} 部 · {LibraryItems.Sum(i => i.EpisodeCount)} 集 · {LibraryItem.FormatBytes(LibraryItems.Sum(i => i.Bytes))}");
    public int LibrarySelectedCount => LibraryItems.Count(i => i.IsSelected);
    public string LibrarySelectionSummary => LocalizationService.IsEnglish ? $"{LibrarySelectedCount} selected" : $"已选择 {LibrarySelectedCount} 部";
    public string LibraryMessage { get => _libraryMessage; private set { _libraryMessage = value; OnChanged(); Status = value; } }
    public string LibraryRoot => string.IsNullOrWhiteSpace(_settings.LibraryFolder) ? _settings.DownloadFolder : _settings.LibraryFolder;

    public void ScanLibrary()
    {
        var selected = LibraryItems.Where(i => i.IsSelected).Select(i => i.Folder).ToHashSet(StringComparer.OrdinalIgnoreCase);
        foreach (var item in _scannedLibrary) item.PropertyChanged -= LibraryItemChanged;
        _scannedLibrary.Clear();
        try
        {
            foreach (var item in _library.Scan(LibraryRoot))
            { item.IsSelected = LibrarySelectMode && selected.Contains(item.Folder); item.PropertyChanged += LibraryItemChanged; _scannedLibrary.Add(item); }
            ApplyLibrarySort(); LibraryMessage = $"媒体库扫描完成：{LibraryItems.Count} 部短剧。";
        }
        catch (Exception ex) { ApplyLibrarySort(); LibraryMessage = "媒体库扫描失败：" + ex.Message; }
    }
    private void ApplyLibrarySort()
    {
        var sorted = _librarySort switch
        {
            0 => _scannedLibrary.OrderByDescending(i => i.CreateTime),
            1 => _scannedLibrary.OrderBy(i => i.CreateTime),
            2 => _scannedLibrary.OrderByDescending(i => i.Views),
            3 => _scannedLibrary.OrderByDescending(i => i.TotalEpisodes),
            _ => _scannedLibrary.OrderBy(i => i.Name, StringComparer.OrdinalIgnoreCase)
        };
        LibraryItems.Clear(); foreach (var item in sorted) LibraryItems.Add(item); NotifyLibraryState();
    }
    public void CycleLibrarySort() { _librarySort = (_librarySort + 1) % 5; ApplyLibrarySort(); }
    public void ToggleLibrarySelection()
    {
        if (LibraryBusy) return;
        LibrarySelectMode = !LibrarySelectMode;
        if (!LibrarySelectMode) SelectLibraryItems(false);
    }
    public void SelectLibraryItems(bool selected) { foreach (var item in LibraryItems) item.IsSelected = selected; NotifyLibraryState(); }
    public void ToggleLibraryItem(LibraryItem item) { if (LibrarySelectMode && !LibraryBusy) { item.IsSelected = !item.IsSelected; NotifyLibraryState(); } }
    public void SelectLibraryItem(LibraryItem item) { LibrarySelectMode = true; item.IsSelected = true; NotifyLibraryState(); }
    private void LibraryItemChanged(object? sender, PropertyChangedEventArgs e) { if (e.PropertyName == nameof(LibraryItem.IsSelected)) NotifyLibraryState(); }
    private void NotifyLibraryState()
    {
        foreach (var name in new[] { nameof(LibrarySelectMode), nameof(LibraryCanAct), nameof(LibraryBusy), nameof(LibraryEmpty), nameof(LibrarySelectLabel), nameof(LibrarySortLabel), nameof(LibrarySummary), nameof(LibrarySelectedCount), nameof(LibrarySelectionSummary) }) OnChanged(name);
    }
    public async Task<bool> QueueLibraryOperationAsync(LibraryItem item, JobKind kind, string speed = "quality")
    {
        if (!LibraryCanAct) return false;
        if (kind == JobKind.Episode) throw new ArgumentException("请选择媒体处理任务。", nameof(kind));
        if (!EnvironmentService.Check(_settings).FfmpegReady) { LibraryMessage = "请先在设置中配置 FFmpeg。"; return false; }
        if (!Directory.Exists(item.Folder)) { LibraryMessage = "该短剧目录已不存在，请刷新媒体库。"; return false; }
        if (Jobs.Any(j => (j.SourceFolder.Equals(item.Folder, StringComparison.OrdinalIgnoreCase) || j.DramaId == item.DramaId && item.DramaId.Length > 0) && j.State is JobState.Queued or JobState.Downloading or JobState.Merging or JobState.Paused))
        { LibraryMessage = "该短剧还有未完成任务，请先到队列等待完成或取消。"; return false; }
        var job = new DownloadJob
        {
            DramaId = string.IsNullOrWhiteSpace(item.DramaId) ? item.Folder : item.DramaId, DramaName = item.Name, EpisodeId = kind.ToString(), Number = 0,
            Kind = kind, SourceFolder = item.Folder, ConversionSpeed = speed, CoverUrl = item.CoverPath, Description = item.Description,
            TotalEpisodes = item.TotalEpisodes, Views = item.Views, CreateTime = item.CreateTime, Language = item.Language
        };
        Jobs.Add(job); _queue?.Enqueue([job]); await SaveQueueStateAsync();
        LibraryMessage = $"已将“{item.Name}”的{job.OperationLabel}任务加入队列，可在下载队列查看进度或取消。"; return true;
    }
    public async Task QueueSelectedLibraryMergesAsync()
    {
        var items = LibraryItems.Where(i => i.IsSelected).ToArray();
        if (items.Length == 0) { LibraryMessage = "请先选择短剧。"; return; }
        var count = 0; foreach (var item in items) if (await QueueLibraryOperationAsync(item, JobKind.Merge)) count++;
        if (count > 0) { if (LibrarySelectMode) ToggleLibrarySelection(); LibraryMessage = $"已将 {count} 部短剧的合并任务加入队列。"; }
    }
    public Task MergeSelectedAsync() => SelectedLibrary is null ? Task.CompletedTask : QueueLibraryOperationAsync(SelectedLibrary, JobKind.Merge);
    public Task ConvertSelectedAsync() => SelectedLibrary is null ? Task.CompletedTask : QueueLibraryOperationAsync(SelectedLibrary, JobKind.Convert);
    public async Task<int> RepairLibraryAsync(LibraryItem item)
    {
        if (SessionChanging || LibraryBusy || _shutdownTask is not null) return 0;
        if (string.IsNullOrWhiteSpace(item.DramaId)) { LibraryMessage = "没有保存短剧 ID，无法在线检查缺集。"; return 0; }
        var environment = EnvironmentService.Check(_settings);
        if (!environment.CookieReady) { LibraryMessage = "请先到设置中登录 TikTok 并保存 Cookie。"; return 0; }
        if (!environment.YtDlpReady || !environment.FfmpegReady) { LibraryMessage = "请先在设置中配置下载工具。"; return 0; }
        if (Jobs.Any(j => j.DramaId == item.DramaId && j.State is JobState.Downloading or JobState.Merging)) { LibraryMessage = "该短剧正在执行任务，请完成或取消后再更新。"; return 0; }
        LibraryBusy = true;
        try
        {
            LibraryMessage = $"正在检查“{item.Name}”的在线剧集…";
            var detail = await _provider.ResolveAsync(item.DramaId, _libraryLifetime.Token);
            _libraryLifetime.Token.ThrowIfCancellationRequested();
            var current = _library.Scan(LibraryRoot).FirstOrDefault(i => i.Folder.Equals(item.Folder, StringComparison.OrdinalIgnoreCase)) ?? item;
            var needed = detail.Episodes.Where(e => !current.Episodes.Any(f => f.Healthy && (f.Id.Length > 0 ? f.Id == e.Id : f.Number == e.Number))).ToArray();
            if (detail.Episodes.Count == 0) { LibraryMessage = "接口没有返回剧集，暂时无法更新。"; return 0; }
            if (needed.Length == 0) { LibraryMessage = "全部剧集已存在，未发现缺失或不完整文件。"; return 0; }
            var drama = detail.Drama with { Name = item.Name, Description = string.IsNullOrWhiteSpace(detail.Drama.Description) ? item.Description : detail.Drama.Description, CoverUrl = detail.Drama.CoverUrl ?? item.CoverUrl };
            var count = await QueueEpisodesAsync(drama, needed, "1080p", Codec, "", item.Folder, repair: true);
            LibraryMessage = count == 0 ? "需要补下载的剧集已在队列中。" : $"已将 {count} 集缺失或不完整剧集加入队列，原目录保留。";
            return count;
        }
        catch (Exception ex) { LibraryMessage = "在线更新失败：" + ex.Message; return 0; }
        finally { LibraryBusy = false; }
    }
    public async Task RepairSelectedLibraryAsync()
    {
        if (!LibraryCanAct) return;
        var items = LibraryItems.Where(i => i.IsSelected).ToArray();
        if (items.Length == 0) { LibraryMessage = "请先选择短剧。"; return; }
        _libraryBatchRepair = true; NotifyLibraryState();
        try
        {
            var count = 0; var messages = new List<string>();
            for (var i = 0; i < items.Length; i++)
            { count += await RepairLibraryAsync(items[i]); messages.Add($"[{i + 1}/{items.Length}] {items[i].Name}：{LibraryMessage}"); }
            LibraryMessage = $"本次共新增 {count} 集补下载任务。" + Environment.NewLine + string.Join(Environment.NewLine, messages);
        }
        finally { _libraryBatchRepair = false; NotifyLibraryState(); }
    }
    public void OpenLibraryFolder(LibraryItem? item = null)
    {
        var folder = item?.Folder ?? LibraryRoot;
        try { Directory.CreateDirectory(folder); Process.Start(new ProcessStartInfo(folder) { UseShellExecute = true }); }
        catch (Exception ex) { LibraryMessage = "打开目录失败：" + ex.Message; }
    }
    public void OpenSelectedFolder() { if (SelectedLibrary is not null) OpenLibraryFolder(SelectedLibrary); }
    public void PlayLibraryItem(LibraryItem item)
    {
        var file = item.PlayPath;
        if (string.IsNullOrEmpty(file) || !File.Exists(file)) { LibraryMessage = "没有可播放的视频文件。"; return; }
        try { Process.Start(new ProcessStartInfo(file) { UseShellExecute = true }); }
        catch (Exception ex) { LibraryMessage = "打开播放器失败：" + ex.Message; }
    }
    public bool DeleteLibraryItem(LibraryItem item)
    {
        if (!LibraryCanAct) return false;
        var root = Path.GetFullPath(LibraryRoot).TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar;
        var folder = Path.GetFullPath(item.Folder);
        if (!folder.StartsWith(root, StringComparison.OrdinalIgnoreCase) || !string.Equals(Path.GetDirectoryName(folder)?.TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar, root, StringComparison.OrdinalIgnoreCase))
        { LibraryMessage = "目录不属于当前媒体库，未执行删除。"; return false; }
        if (!Directory.Exists(folder) || (File.GetAttributes(folder) & FileAttributes.ReparsePoint) != 0)
        { LibraryMessage = "目录不存在或为链接目录，未执行删除。"; return false; }
        if (Jobs.Any(j => (j.DramaId == item.DramaId && item.DramaId.Length > 0 || j.SourceFolder.Equals(item.Folder, StringComparison.OrdinalIgnoreCase)) && j.State is JobState.Queued or JobState.Downloading or JobState.Merging or JobState.Paused))
        { LibraryMessage = "该短剧仍有队列任务，请先取消后再移入回收站。"; return false; }
        if (!RecycleBinService.MoveDirectory(folder)) { LibraryMessage = "移入回收站失败，文件可能正在播放或占用。"; return false; }
        item.PropertyChanged -= LibraryItemChanged; _scannedLibrary.Remove(item); LibraryItems.Remove(item); NotifyLibraryState();
        LibraryMessage = $"“{item.Name}”已移入回收站。"; return true;
    }
    public void DeleteSelectedLibrary() { if (SelectedLibrary is not null && DeleteLibraryItem(SelectedLibrary)) SelectedLibrary = null; }
}
