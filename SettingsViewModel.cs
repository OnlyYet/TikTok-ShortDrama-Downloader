using System.Diagnostics;
using System.Windows;
using ShortDramaCN.Services;

namespace ShortDramaCN;

public sealed partial class MainViewModel
{
    private bool _settingsReady, _settingsBusy, _sessionChanging;
    private int _storageGeneration;
    private Task _settingsSaveTask = Task.CompletedTask;
    private AccountProfile? _accountProfile;
    private string _settingsMessage = LocalizationService.T("更改选项后自动保存。", "Changes are saved automatically."), _storageSummary = LocalizationService.T("尚未统计", "Not calculated"), _cacheSummary = LocalizationService.T("尚未统计", "Not calculated");
    public bool SettingsBusy { get => _settingsBusy; private set { _settingsBusy = value; OnChanged(); OnChanged(nameof(SettingsCanAct)); } }
    public bool SettingsCanAct => !SettingsBusy && !SessionChanging && _shutdownTask is null;
    public bool SessionChanging
    {
        get => _sessionChanging;
        private set
        {
            _sessionChanging = value;
            foreach (var name in new[] { nameof(SessionChanging), nameof(SettingsCanAct), nameof(QueueCanAct), nameof(LibraryCanAct) }) OnChanged(name);
            NotifyInputState();
        }
    }
    public string SettingsMessage { get => _settingsMessage; private set { _settingsMessage = value; OnChanged(); } }
    public string StorageSummary { get => _storageSummary; private set { _storageSummary = value; OnChanged(); } }
    public string CacheSummary { get => _cacheSummary; private set { _cacheSummary = value; OnChanged(); } }
    public bool HasSavedSession => TikTokLoginService.HasValidSession(CookieFile);
    public bool HasNoSavedSession => !HasSavedSession;
    public string AccountActionLabel => HasSavedSession ? LocalizationService.T("管理 TikTok 账号", "Manage TikTok Account") : LocalizationService.T("点击登录 TikTok", "Sign in to TikTok");
    public string AccountDisplayName => HasSavedSession && _accountProfile is { } profile ? (string.IsNullOrWhiteSpace(profile.Nickname) ? profile.UniqueId : profile.Nickname) : AccountStatus;
    public string AccountHandle => HasSavedSession && !string.IsNullOrWhiteSpace(_accountProfile?.UniqueId) ? "@" + _accountProfile.UniqueId.TrimStart('@') : SessionDescription;
    public string? AccountAvatarUrl => HasSavedSession && !string.IsNullOrWhiteSpace(_accountProfile?.AvatarUrl) ? _accountProfile.AvatarUrl : null;
    public bool HasAccountAvatar => AccountAvatarUrl is not null;
    public string SessionDescription => HasSavedSession ? LocalizationService.T("已保存本地登录会话；在线状态可通过会话测试确认。", "Local session saved; use Session Test to verify online status.") : LocalizationService.T("登录后保存 Cookie，用于浏览、解析和下载。", "Sign in to save cookies for browsing, parsing, and downloading.");
    public string ParallelHint => LocalizationService.IsEnglish
        ? $"{MaxConcurrent} episodes per drama · {MaxSeries} × {MaxConcurrent} = {MaxSeries * MaxConcurrent} total (max 16)"
        : $"每部同时下载 {MaxConcurrent} 集 · {MaxSeries} × {MaxConcurrent} = {MaxSeries * MaxConcurrent} 个下载（上限 16）";
    public int MaxSeriesLimit => Math.Clamp(16 / Math.Max(1, MaxConcurrent), 1, 8);
    public int MaxConcurrentLimit => Math.Clamp(16 / Math.Max(1, MaxSeries), 1, 8);
    public bool DarkMode { get => _settings.DarkMode; set { if (_settings.DarkMode == value) return; _settings.DarkMode = value; ThemeService.Apply(value); OnChanged(); OnChanged(nameof(DarkThemeSelected)); OnChanged(nameof(LightMode)); foreach (var group in QueueGroups) group.Refresh(); SettingsChanged(); } }
    public bool DarkThemeSelected { get => DarkMode; set { if (value) DarkMode = true; } }
    public bool LightMode { get => !DarkMode; set { if (value) DarkMode = false; } }
    public string UiLanguage
    {
        get => LocalizationService.Normalize(_settings.Language);
        set
        {
            var normalized = LocalizationService.Normalize(value);
            if (string.Equals(_settings.Language, normalized, StringComparison.OrdinalIgnoreCase) && LocalizationService.CurrentLanguage == normalized) return;
            _settings.Language = normalized;
            LocalizationService.Apply(normalized);
            RefreshLocalizedText();
            SettingsChanged();
        }
    }
    public bool ChineseLanguageSelected { get => !LocalizationService.IsEnglish; set { if (value) UiLanguage = "zh-CN"; } }
    public bool EnglishLanguageSelected { get => LocalizationService.IsEnglish; set { if (value) UiLanguage = "en-US"; } }
    public string AppVersion => LocalizationService.T("短剧下载器 · 开源版 ", "ShortDrama Downloader ") + (typeof(MainViewModel).Assembly.GetName().Version?.ToString(3) ?? "1.0.0");
    public string? ThirdPartyNoticesPath => new[] { Path.Combine(AppContext.BaseDirectory, "licenses", "THIRD-PARTY-NOTICES.txt"), Path.Combine(AppContext.BaseDirectory, "THIRD-PARTY-NOTICES.txt") }.FirstOrDefault(File.Exists);
    public bool HasThirdPartyNotices => ThirdPartyNoticesPath is not null;

    private static string NormalizeCodec(string? codec) => codec?.Replace(".", "").Equals("h264", StringComparison.OrdinalIgnoreCase) == true ? "H.264" : "HEVC";
    private void NormalizeSettings()
    {
        _settings.MaxSeries = Math.Clamp(_settings.MaxSeries, 1, 8);
        _settings.MaxConcurrent = Math.Clamp(_settings.MaxConcurrent, 1, Math.Clamp(16 / _settings.MaxSeries, 1, 8));
        _settings.Codec = NormalizeCodec(_settings.Codec);
        if (_settings.Quality is not ("1080p" or "720p" or "540p")) _settings.Quality = "1080p";
        if (string.IsNullOrWhiteSpace(_settings.DownloadFolder)) _settings.DownloadFolder = new AppSettings().DownloadFolder;
        _settings.CookieFile ??= ""; _settings.YtDlpPath ??= ""; _settings.FfmpegPath ??= ""; _settings.LibraryFolder ??= "";
    }
    private void SetParallel(int value, bool seriesDrove)
    {
        var next = Math.Clamp(value, 1, 8);
        if (seriesDrove)
        { _settings.MaxSeries = next; _settings.MaxConcurrent = Math.Min(Math.Clamp(_settings.MaxConcurrent, 1, 8), 16 / next); }
        else
        { _settings.MaxConcurrent = next; _settings.MaxSeries = Math.Min(Math.Clamp(_settings.MaxSeries, 1, 8), 16 / next); }
        foreach (var name in new[] { nameof(MaxConcurrent), nameof(MaxSeries), nameof(MaxSeriesLimit), nameof(MaxConcurrentLimit), nameof(ParallelHint) }) OnChanged(name);
        _queue?.SettingsUpdated(); SettingsChanged();
    }
    private void SettingsChanged()
    {
        if (!_settingsReady) return;
        _settingsSaveTask = PersistSettingsChangeAsync();
    }
    private async Task PersistSettingsChangeAsync()
    {
        try { await SaveSettingsAsync(); SettingsMessage = LocalizationService.T("更改已自动保存。", "Changes saved automatically."); }
        catch (Exception ex) { SettingsMessage = LocalizationService.T("保存设置失败：", "Failed to save settings: ") + ex.Message; Status = SettingsMessage; }
    }
    private void RefreshLocalizedText()
    {
        PageTitle = LocalizedPageTitle(_selectedPage);
        SettingsMessage = LocalizationService.T("更改选项后自动保存。", "Changes are saved automatically.");
        foreach (var name in new[] { nameof(UiLanguage), nameof(ChineseLanguageSelected), nameof(EnglishLanguageSelected), nameof(AppVersion), nameof(ParallelHint), nameof(BrowseMessage), nameof(SelectionSummary), nameof(InputEmptyMessage), nameof(QueueSummary), nameof(RecoverySummary), nameof(QueueToolsMessage), nameof(LibrarySelectLabel), nameof(LibrarySortLabel), nameof(LibrarySummary), nameof(LibrarySelectionSummary) }) OnChanged(name);
        NotifySettingsAccount();
        RefreshQueueTools();
        foreach (var group in QueueGroups) group.Refresh();
        _ = RefreshSettingsPageAsync();
    }
    public Task FlushSettingsAsync() => _settingsSaveTask;
    private void NotifySettingsAccount()
    {
        _accountProfile = AccountProfileStore.Load(CookieFile, Path.Combine(_store.Root, "auth"));
        foreach (var name in new[] { nameof(AccountStatus), nameof(HasSavedSession), nameof(HasNoSavedSession), nameof(SessionDescription), nameof(AccountActionLabel), nameof(AccountDisplayName), nameof(AccountHandle), nameof(AccountAvatarUrl), nameof(HasAccountAvatar) }) OnChanged(name);
    }
    private void NotifySettingsProperties()
    {
        foreach (var name in new[] { nameof(Settings), nameof(DownloadFolder), nameof(LibraryRoot), nameof(YtDlpPath), nameof(FfmpegPath), nameof(CookieFile), nameof(Quality), nameof(Codec), nameof(MaxConcurrent), nameof(MaxSeries), nameof(MaxSeriesLimit), nameof(MaxConcurrentLimit), nameof(ParallelHint), nameof(DarkMode), nameof(DarkThemeSelected), nameof(LightMode), nameof(UiLanguage), nameof(ChineseLanguageSelected), nameof(EnglishLanguageSelected), nameof(AppVersion), nameof(SelectedShelf), nameof(SelectedRegion), nameof(CanFilter), nameof(HasThirdPartyNotices) }) OnChanged(name);
        NotifySettingsAccount();
    }
    public async Task RefreshSettingsPageAsync()
    {
        NotifySettingsAccount();
        var generation = ++_storageGeneration;
        StorageSummary = LocalizationService.T("正在统计…", "Calculating…");
        var libraryRoot = LibraryRoot; var downloadRoot = DownloadFolder;
        try
        {
            var result = await Task.Run(() =>
            {
                var items = _library.Scan(libraryRoot);
                var bytes = _maintenance.CacheBytes([libraryRoot, downloadRoot]);
                return (Count: items.Count, Episodes: items.Sum(i => i.EpisodeCount), Bytes: items.Sum(i => i.Bytes), Cache: bytes);
            });
            if (generation != _storageGeneration) return;
            StorageSummary = result.Count == 0
                ? LocalizationService.T("还没有下载内容", "No downloads yet")
                : (LocalizationService.IsEnglish
                    ? $"{result.Count} dramas · {result.Episodes} eps · {LibraryItem.FormatBytes(result.Bytes)}"
                    : $"{result.Count} 部短剧 · {result.Episodes} 集 · {LibraryItem.FormatBytes(result.Bytes)}");
            CacheSummary = LocalizationService.T("临时预览与应用日志 · ", "Temp previews & logs · ") + LibraryItem.FormatBytes(result.Cache);
        }
        catch (Exception ex) { if (generation == _storageGeneration) { StorageSummary = LocalizationService.T("统计失败", "Failed"); SettingsMessage = LocalizationService.T("读取存储信息失败：", "Failed to read storage info: ") + ex.Message; } }
    }
    public async Task ClearSettingsCacheAsync()
    {
        if (!SettingsCanAct) return;
        await ClearSettingsCacheCoreAsync();
    }
    private async Task ClearSettingsCacheCoreAsync()
    {
        SettingsBusy = true;
        try
        {
            var protectedFiles = Jobs.Where(j => j.State is JobState.Downloading or JobState.Merging).Select(j => j.LogPath).OfType<string>().ToArray();
            var protectedFolders = new List<string> { DownloadFolder, LibraryRoot };
            if (Application.Current?.Windows.OfType<PreviewWindow>().Any() == true || EpisodeMetadataService.ActivePreviews > 0) protectedFolders.Add(_maintenance.PreviewRoot);
            var result = await Task.Run(() => _maintenance.ClearCache(protectedFiles, protectedFolders));
            await RefreshSettingsPageAsync();
            SettingsMessage = $"已清理 {result.DeletedFiles} 个缓存文件（{LibraryItem.FormatBytes(result.DeletedBytes)}）" + (result.SkippedFiles > 0 || result.Errors.Count > 0 ? $"；有 {result.SkippedFiles} 项保留或正在使用。" : "。");
            Status = SettingsMessage;
        }
        catch (Exception ex) { SettingsMessage = "清理缓存失败：" + ex.Message; }
        finally { SettingsBusy = false; }
    }
    public bool CanChangeSession()
    {
        if (!SettingsCanAct) return false;
        if (InputBusy || InputQueueBusy || LibraryBusy || _libraryBatchRepair || QueueBusy || Jobs.Any(j => j.State is JobState.Queued or JobState.Downloading or JobState.Merging))
        { SettingsMessage = "请先等待队列完成或取消任务，再切换账号或恢复默认。"; Status = SettingsMessage; return false; }
        return true;
    }
    public async Task<bool> LogoutSettingsAsync(Func<Task>? clearBrowserSession = null)
    {
        if (!CanChangeSession()) return false;
        SessionChanging = true;
        try { return await LogoutSettingsCoreAsync(clearBrowserSession); }
        finally { SessionChanging = false; }
    }
    private async Task<bool> LogoutSettingsCoreAsync(Func<Task>? clearBrowserSession)
    {
        SettingsBusy = true;
        try
        {
            _browseCts?.Cancel(); ++_browseGeneration;
            if (clearBrowserSession is not null) await clearBrowserSession();
            await TikTokLoginService.ClearSessionAsync(Path.Combine(_store.Root, "auth"));
            CookieFile = ""; await FlushSettingsAsync(); await SaveSettingsAsync();
            ReplaceDramas([]); _shelfSnapshot = null; HasMore = false; BrowseBusy = false; ResultsMode = false; BrowseError = ""; FiltersOpen = false; FilterGroups.Clear();
            InputResults.Clear(); _inputDetails.Clear(); _inputFromPaste = false; _inputBatchSummary = ""; ShowInputMessage(""); NotifyInputState();
            SettingsMessage = "已退出 TikTok，会话与浏览器登录状态已清除。"; Status = SettingsMessage;
            return true;
        }
        catch (Exception ex) { SettingsMessage = "退出未完成，请重试：" + ex.Message; Status = SettingsMessage; return false; }
        finally { SettingsBusy = false; NotifySettingsAccount(); }
    }
    public async Task<bool> ResetSettingsAsync(Func<Task>? clearBrowserSession = null)
    {
        if (!CanChangeSession()) return false;
        SessionChanging = true;
        try
        {
            if (!await LogoutSettingsCoreAsync(clearBrowserSession)) return false;
            await ClearSettingsCacheCoreAsync();
            await FlushSettingsAsync();
            // Workers keep this object, so copy defaults into the same instance.
            DownloadQueueService.PinEpisodeFolders(Jobs, DownloadFolder);
            var defaults = new AppSettings { YtDlpPath = EnvironmentService.FindBundledTool("yt-dlp.exe") ?? "", FfmpegPath = EnvironmentService.FindBundledTool("ffmpeg.exe") ?? "" };
            foreach (var property in typeof(AppSettings).GetProperties()) property.SetValue(_settings, property.GetValue(defaults));
            _nativeProvider.SetCookieFile(""); ThemeService.Apply(true); LocalizationService.Apply(_settings.Language); foreach (var group in QueueGroups) group.Refresh(); NotifySettingsProperties();
            await SaveSettingsAsync(); await RefreshSettingsPageAsync();
            SettingsMessage = "已恢复默认设置，下载视频、封面、简介和队列记录均保留。"; Status = SettingsMessage; return true;
        }
        finally { SessionChanging = false; }
    }
    public void OpenThirdPartyNotices()
    {
        if (ThirdPartyNoticesPath is not { } path) { SettingsMessage = "当前发布包中未找到第三方声明文件。"; return; }
        try { Process.Start(new ProcessStartInfo(path) { UseShellExecute = true }); }
        catch (Exception ex) { SettingsMessage = "打开第三方声明失败：" + ex.Message; }
    }
}
