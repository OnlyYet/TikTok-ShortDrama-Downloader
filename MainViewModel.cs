using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Runtime.CompilerServices;
using Microsoft.Win32;
using ShortDramaCN.Services;

namespace ShortDramaCN;

public sealed partial class MainViewModel : INotifyPropertyChanged
{
    private readonly SettingsStore _store;
    private readonly MaintenanceService _maintenance;
    private readonly TikTokDramaProvider _nativeProvider = new();
    private IDramaProvider _provider;
    private readonly MediaLibraryService _library = new();
    private DownloadQueueService? _queue;
    private AppSettings _settings = new();
    private string _keyword = "", _input = "", _status = LocalizationService.T("准备就绪", "Ready"), _pageTitle = LocalizationService.T("发现短剧", "Discover"), _selectedPage = "发现";
    private LibraryItem? _selectedLibrary;

    public MainViewModel(SettingsStore? store = null, string? previewRoot = null)
    {
        _store = store ?? new(); _provider = _nativeProvider;
        _maintenance = new MaintenanceService(_store, previewRoot);
        InputResults.CollectionChanged += (_, _) => NotifyInputState();
        Jobs.CollectionChanged += QueueJobsChanged;
    }

    public void SetProvider(IDramaProvider provider) => _provider = provider;

    public ObservableCollection<DramaCard> Dramas { get; } = [];
    public ObservableCollection<DownloadJob> Jobs { get; } = [];
    public ObservableCollection<LibraryItem> LibraryItems { get; } = [];
    public string Keyword { get => _keyword; set { _keyword = value; OnChanged(); } }
    public string Input { get => _input; set { _input = value; OnChanged(); } }
    public string Status { get => _status; set { _status = value; OnChanged(); } }
    public string PageTitle { get => _pageTitle; set { _pageTitle = value; OnChanged(); } }
    public string SelectedPage { get => _selectedPage; set { _selectedPage = value; PageTitle = LocalizedPageTitle(value); OnChanged(); } }
    private static string LocalizedPageTitle(string page) => page switch
    {
        "发现" => LocalizationService.T("发现短剧", "Discover"),
        "下载" => LocalizationService.T("解析与下载", "Parse & Download"),
        "队列" => LocalizationService.T("下载队列", "Download Queue"),
        "媒体库" => LocalizationService.T("我的媒体库", "My Library"),
        _ => LocalizationService.T("设置", "Settings")
    };
    public LibraryItem? SelectedLibrary { get => _selectedLibrary; set { _selectedLibrary = value; OnChanged(); } }
    public AppSettings Settings => _settings;
    public string DownloadFolder { get => _settings.DownloadFolder; set { if (_settings.DownloadFolder == value) return; DownloadQueueService.PinEpisodeFolders(Jobs, _settings.DownloadFolder); _settings.DownloadFolder = value; OnChanged(); OnChanged(nameof(LibraryRoot)); SettingsChanged(); } }
    public string YtDlpPath { get => _settings.YtDlpPath; set { if (_settings.YtDlpPath == value) return; _settings.YtDlpPath = value; OnChanged(); SettingsChanged(); } }
    public string FfmpegPath { get => _settings.FfmpegPath; set { if (_settings.FfmpegPath == value) return; _settings.FfmpegPath = value; OnChanged(); SettingsChanged(); } }
    public string CookieFile { get => _settings.CookieFile; set { _settings.CookieFile = value; _nativeProvider.SetCookieFile(value); OnChanged(); NotifySettingsAccount(); SettingsChanged(); } }
    public string Quality { get => _settings.Quality; set { if (value is not ("1080p" or "720p" or "540p") || _settings.Quality == value) return; _settings.Quality = value; OnChanged(); SettingsChanged(); } }
    public string Codec { get => _settings.Codec; set { var codec = NormalizeCodec(value); if (_settings.Codec == codec) return; _settings.Codec = codec; OnChanged(); SettingsChanged(); } }
    public string SubtitleLanguages { get; set; } = "";
    public int MaxConcurrent { get => _settings.MaxConcurrent; set => SetParallel(value, false); }
    public int MaxSeries { get => _settings.MaxSeries; set => SetParallel(value, true); }

    public async Task InitializeAsync(bool loadBrowse = true)
    {
        _settings = await _store.LoadSettingsAsync();
        _settings.BatchDownloadCount = Math.Clamp(_settings.BatchDownloadCount, 1, 500);
        _batchDownloadCount = _settings.BatchDownloadCount;
        _batchDownloadCountText = _batchDownloadCount.ToString();
        _allowRepeatDownloads = _settings.AllowRepeatDownloads;
        _downloadedDramaIds.Clear(); _downloadedDramaIds.UnionWith(await _store.LoadDownloadedDramaIdsAsync());
        _settings.YtDlpPath = ExistingOrDefault(_settings.YtDlpPath, EnvironmentService.FindBundledTool("yt-dlp.exe"));
        _settings.FfmpegPath = ExistingOrDefault(_settings.FfmpegPath, EnvironmentService.FindBundledTool("ffmpeg.exe"));
        NormalizeSettings();
        ThemeService.Apply(_settings.DarkMode);
        LocalizationService.Apply(_settings.Language);
        PageTitle = LocalizedPageTitle(_selectedPage);
        _nativeProvider.SetCookieFile(_settings.CookieFile);
        OnChanged(nameof(Settings)); OnChanged(nameof(DownloadFolder)); OnChanged(nameof(YtDlpPath)); OnChanged(nameof(FfmpegPath)); OnChanged(nameof(CookieFile)); OnChanged(nameof(Quality)); OnChanged(nameof(Codec)); OnChanged(nameof(MaxConcurrent));
        foreach (var j in await _store.LoadQueueAsync()) Jobs.Add(j);
        _queue = new DownloadQueueService(_store) { PendingJobs = Jobs };
        _queue.JobChanged += (_, job) =>
        {
            RefreshQueueOnDispatcher();
            if (job.State == JobState.Done && job.Kind == JobKind.Episode)
                DispatchToUi(() => _ = TryMarkDownloadedDramaAsync(job.DramaId));
        };
        _queue.PersistenceFailed += (_, message) =>
        {
            var dispatcher = System.Windows.Application.Current?.Dispatcher;
            if (dispatcher is not null && !dispatcher.HasShutdownStarted) dispatcher.BeginInvoke(new Action(() => Status = message));
        };
        _queue.Start(Jobs, _settings);
        if (Jobs.Count > 0) await _queue.SaveAsync();
        _settingsReady = true; NotifySettingsProperties();
        RefreshQueueState(); RefreshQueueTools();
        OnChanged(nameof(MaxSeries));
        if (HasRecoveredQueue) SelectedPage = "队列";
        OnChanged(nameof(SelectedShelf)); OnChanged(nameof(SelectedRegion)); OnChanged(nameof(AccountStatus)); OnChanged(nameof(CanFilter));
        OnChanged(nameof(BatchDownloadCount)); OnChanged(nameof(AllowRepeatDownloads));
        if (loadBrowse) await SearchAsync("");
    }

    private async Task TryMarkDownloadedDramaAsync(string dramaId)
    {
        if (_downloadedDramaIds.Contains(dramaId)) return;
        var jobs = Jobs.Where(j => j.Kind == JobKind.Episode && j.DramaId == dramaId).ToArray();
        if (jobs.Length == 0 || jobs.Any(j => j.State != JobState.Done)) return;
        var expected = jobs.Max(j => j.TotalEpisodes);
        var folder = jobs.Select(j => j.SourceFolder).FirstOrDefault(p => !string.IsNullOrWhiteSpace(p));
        if (expected <= 0 || string.IsNullOrWhiteSpace(folder) || !MediaLibraryService.IsCompleteTikTokDrama(folder, dramaId, expected)) return;
        var name = jobs[0].DramaName;
        try { await _store.MarkDramaDownloadedAsync(dramaId, name); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        { Status = $"《{name}》已完整下载，但已下载标记保存失败：{ex.Message}"; return; }
        _downloadedDramaIds.Add(dramaId);
        foreach (var card in Dramas.Where(x => x.Id == dramaId)) card.IsDownloaded = true;
    }

    private static void DispatchToUi(Action action)
    {
        var dispatcher = System.Windows.Application.Current?.Dispatcher;
        if (dispatcher is not null && !dispatcher.CheckAccess())
        { if (!dispatcher.HasShutdownStarted) dispatcher.BeginInvoke(action); }
        else action();
    }

    private static string ExistingOrDefault(string current, string? fallback) => !string.IsNullOrWhiteSpace(current) && File.Exists(current) ? current : fallback ?? current;

    public async Task SearchAsync(string keyword)
    {
        await LoadBrowseAsync(keyword);
    }

    public async Task<int> QueueEpisodesAsync(DramaCard drama, IEnumerable<EpisodeItem> episodes, string quality, string codec, string subtitles, string? outputFolder = null, bool repair = false, bool repeat = false)
    {
        if (_shutdownTask is not null) throw new InvalidOperationException("软件正在关闭，不能添加下载任务。");
        if (SessionChanging) throw new InvalidOperationException("正在切换会话或恢复设置，请稍后添加任务。");
        var added = new List<DownloadJob>();
        foreach (var e in episodes)
        {
            if (!repeat && Jobs.Any(j => j.Kind == JobKind.Episode && j.EpisodeId == e.Id && (repair || j.Quality == quality) && j.State is not JobState.Error and not JobState.Canceled && (!repair || j.State != JobState.Done))) continue;
            var job = new DownloadJob { DramaId = drama.Id, DramaName = drama.Name, EpisodeId = e.Id, Number = e.Number, Quality = quality, Codec = codec, SubtitleLanguages = subtitles, CoverUrl = drama.CoverUrl ?? drama.ThumbUrl, Description = drama.Description, SourceFolder = outputFolder ?? "", OverwriteExisting = repair, TotalEpisodes = drama.EpisodeCount, Views = drama.Views, CreateTime = drama.CreateTime, Language = drama.Language };
            Jobs.Add(job); added.Add(job);
        }
        _queue?.Enqueue(added); await SaveQueueStateAsync();
        Status = added.Count == 0 ? "所选剧集已在队列中。" : $"已加入 {added.Count} 集到下载队列。";
        OnChanged(nameof(QueueCount));
        return added.Count;
    }

    public async Task SaveSettingsAsync()
    { NormalizeSettings(); await _store.SaveSettingsAsync(_settings); RefreshQueueTools(); _queue?.SettingsUpdated(); Status = LocalizationService.T("设置已自动保存。", "Settings saved automatically."); }
    public void BrowseFor(string target)
    {
        if (target == "cookie" && !CanChangeSession()) return;
        if (target == "folder")
        {
            var folder = new OpenFolderDialog { Title = "选择文件夹" };
            if (folder.ShowDialog() == true) DownloadFolder = folder.FolderName;
            return;
        }
        var dialog = new OpenFileDialog { Title = "选择可执行文件或文件", Filter = "所有文件|*.*" };
        if (dialog.ShowDialog() != true) return;
        if (target == "yt") YtDlpPath = dialog.FileName;
        else if (target == "ffmpeg") FfmpegPath = dialog.FileName;
        else
        {
            if (!TikTokLoginService.HasValidSession(dialog.FileName)) { Status = "该文件没有有效的 TikTok 登录会话，请重新选择或网页登录。"; return; }
            _browseCts?.Cancel(); ++_browseGeneration; BrowseBusy = false;
            ReplaceDramas([]); _shelfSnapshot = null; HasMore = false; ResultsMode = false;
            InputResults.Clear(); _inputDetails.Clear(); _inputFromPaste = false; _inputBatchSummary = ""; NotifyInputState();
            CookieFile = dialog.FileName;
        }
    }

    public async Task CancelJobAsync(DownloadJob? job)
    { if (job is null) return; if (_queue is not null) await _queue.CancelAsync(job); else job.State = JobState.Canceled; await SaveQueueStateAsync(); }
    public async Task RetryJobAsync(DownloadJob? job)
    { if (SessionChanging || job is null || job.State is not (JobState.Error or JobState.Canceled)) return; if (_queue is not null) await _queue.RetryAsync(job); else { job.State = JobState.Queued; job.Progress = 0; job.Speed = job.Eta = ""; job.Message = "重新排队"; } await SaveQueueStateAsync(); }
    public async Task ClearFinishedAsync()
    { if (_queue is not null) await _queue.ClearFinishedAsync(); foreach (var j in Jobs.Where(j => j.State is JobState.Done or JobState.Canceled).ToArray()) Jobs.Remove(j); await SaveQueueStateAsync(); Status = "已清理已完成任务。"; }
    public async Task TestConnectionAsync()
    {
        if (SessionChanging) return;
        if (!HasSavedSession) { Status = "请先登录 TikTok 并保存有效会话，再进行测试。"; return; }
        try { Status = "正在测试 TikTok 请求…"; var result = await _provider.SearchAsync("短剧"); Status = $"TikTok 请求成功，返回 {result.Count} 条结果；具体登录权限以 TikTok 响应为准。"; }
        catch (Exception ex) { Status = "TikTok 会话测试失败：" + ex.Message; }
    }
    public void CheckEnvironment() => Status = EnvironmentService.Check(_settings).Report;
    public string? GetPreviewFile() => SelectedLibrary is null ? null : _library.GetPreviewFile(SelectedLibrary);
    public void OpenSelectedJobLog(DownloadJob? job)
    {
        if (job is null || string.IsNullOrWhiteSpace(job.LogPath) || !File.Exists(job.LogPath))
        { Status = job is { Kind: JobKind.Episode, State: JobState.Done } ? "下载已完成，下载日志已自动清理。" : "该任务还没有可查看的日志。"; return; }
        Process.Start(new ProcessStartInfo(job.LogPath) { UseShellExecute = true });
    }
    public void OpenVideoFolder() { try { Directory.CreateDirectory(DownloadFolder); System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(DownloadFolder) { UseShellExecute = true }); } catch (Exception ex) { Status = "打开下载目录失败：" + ex.Message; } }
    public event PropertyChangedEventHandler? PropertyChanged;
    private void OnChanged([CallerMemberName] string? name = null) => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
}
