using System.Collections.ObjectModel;
using System.ComponentModel;
using ShortDramaCN.Services;

namespace ShortDramaCN;

public sealed partial class MainViewModel
{
    private CancellationTokenSource? _browseCts;
    private int _browseGeneration;
    private string _cursor = "", _browseError = "", _resultsTitle = "", _searchTerm = "";
    private bool _browseBusy, _hasMore, _resultsMode, _filtersOpen;
    private int _batchDownloadCount = 10;
    private string _batchDownloadCountText = "10";
    private bool _allowRepeatDownloads;
    private readonly HashSet<string> _downloadedDramaIds = new(StringComparer.Ordinal);
    private (DramaCard[] Items, string Cursor, bool HasMore)? _shelfSnapshot;
    private readonly SemaphoreSlim _quickDownloadGate = new(1);

    public static IReadOnlyList<RegionOption> Regions { get; } = new[] {
        new RegionOption("auto", "自动地区"), new("US", "美国"), new("GB", "英国"), new("CA", "加拿大"), new("AU", "澳大利亚"),
        new("IN", "印度"), new("PH", "菲律宾"), new("SG", "新加坡"), new("MY", "马来西亚"), new("ID", "印度尼西亚"),
        new("TH", "泰国"), new("VN", "越南"), new("BR", "巴西"), new("MX", "墨西哥"), new("KH", "柬埔寨") };
    public int SelectedShelf => _settings.BrowseShelf;
    public string SelectedRegion => _settings.BrowseRegion;
    public bool BrowseBusy { get => _browseBusy; private set { _browseBusy = value; OnChanged(); OnChanged(nameof(BrowseMessage)); } }
    public string BrowseError { get => _browseError; private set { _browseError = value; OnChanged(); OnChanged(nameof(BrowseMessage)); } }
    public string BrowseMessage => BrowseBusy
        ? LocalizationService.T("正在加载短剧…", "Loading dramas…")
        : BrowseError.Length > 0 ? BrowseError
        : Dramas.Count == 0 ? LocalizationService.T("没有找到短剧，请尝试其他分类、地区或关键词。", "No dramas found. Try another category, region, or keyword.") : "";
    public bool HasMore { get => _hasMore; private set { _hasMore = value; OnChanged(); } }
    public bool ResultsMode { get => _resultsMode; private set { _resultsMode = value; OnChanged(); OnChanged(nameof(CanFilter)); } }
    public string ResultsTitle { get => _resultsTitle; private set { _resultsTitle = value; OnChanged(); } }
    public bool CanFilter => !ResultsMode && SelectedShelf == 10;
    public bool FiltersOpen { get => _filtersOpen; set { _filtersOpen = value && CanFilter; OnChanged(); } }
    public ObservableCollection<FilterGroupViewModel> FilterGroups { get; } = [];
    public string FilterStatus { get; private set; } = "";
    public int SelectedDramaCount => Dramas.Count(x => x.IsSelected);
    public string SelectionSummary => LocalizationService.IsEnglish
        ? $"{SelectedDramaCount} selected · {Dramas.Where(x => x.IsSelected).Sum(x => x.EpisodeCount)} eps"
        : $"已选择 {SelectedDramaCount} 部 · {Dramas.Where(x => x.IsSelected).Sum(x => x.EpisodeCount)} 集";
    public bool AnyDramaSelected => SelectedDramaCount > 0;
    public int QueueCount => QueueGroups.Count;
    public int BatchDownloadCount
    {
        get => _batchDownloadCount;
        private set { var count = Math.Clamp(value, 1, 500); if (_batchDownloadCount == count) return; _batchDownloadCount = count; _batchDownloadCountText = count.ToString(); _settings.BatchDownloadCount = count; OnChanged(); OnChanged(nameof(BatchDownloadCountText)); PersistBatchSettings(); }
    }
    public string BatchDownloadCountText
    {
        get => _batchDownloadCountText;
        set
        {
            _batchDownloadCountText = value;
            OnChanged();
            if (int.TryParse(value, out var count) && count is >= 1 and <= 500)
            {
                _batchDownloadCount = count; _settings.BatchDownloadCount = count;
                OnChanged(nameof(BatchDownloadCount)); PersistBatchSettings();
            }
        }
    }
    public bool AllowRepeatDownloads
    {
        get => _allowRepeatDownloads;
        set { if (_allowRepeatDownloads == value) return; _allowRepeatDownloads = value; _settings.AllowRepeatDownloads = value; OnChanged(); PersistBatchSettings(); }
    }
    public string AccountStatus => HasSavedSession
        ? LocalizationService.T("已保存 TikTok 会话", "TikTok Session Saved")
        : LocalizationService.T("未保存有效 TikTok 会话", "Not Signed In");

    private CatalogQuery CurrentQuery => new((CatalogShelf)SelectedShelf, SelectedRegion,
        FilterGroups.Where(x => !x.IsRelease).Select(x => x.Selected.Id).ToArray(),
        FilterGroups.FirstOrDefault(x => x.IsRelease)?.Selected.DateType ?? 0);

    private (int Generation, CancellationToken Token) NewBrowseRequest()
    {
        _browseCts?.Cancel(); _browseCts?.Dispose(); _browseCts = new();
        return (++_browseGeneration, _browseCts.Token);
    }

    private void ReplaceDramas(IEnumerable<DramaCard> cards)
    {
        foreach (var card in Dramas) card.PropertyChanged -= CardSelectionChanged;
        Dramas.Clear(); AppendDramas(cards); SelectionChanged();
    }
    private void AppendDramas(IEnumerable<DramaCard> cards)
    {
        var ids = Dramas.Select(x => x.Id).ToHashSet();
        foreach (var card in cards) if (ids.Add(card.Id)) { card.IsDownloaded = _downloadedDramaIds.Contains(card.Id); card.PropertyChanged += CardSelectionChanged; Dramas.Add(card); }
        OnChanged(nameof(BrowseMessage));
    }

    private void PersistBatchSettings()
    {
        if (_settingsReady) _ = _store.SaveSettingsAsync(_settings);
    }

    public static IReadOnlyList<DramaCard> SelectBatchCandidates(IEnumerable<DramaCard> cards, int count, bool allowRepeat)
    {
        var limit = Math.Clamp(count, 1, 500);
        return cards.Where(card => allowRepeat || !card.IsDownloaded).Take(limit).ToArray();
    }

    public async Task QueueBatchDramasAsync()
    {
        if (!int.TryParse(BatchDownloadCountText, out var requested) || requested is < 1 or > 500)
        { Status = "请输入 1 到 500 之间的短剧部数。"; return; }
        if (SessionChanging) { Status = "正在切换会话，请稍后再开始批量下载。"; return; }
        var candidates = SelectBatchCandidates(Dramas, requested, AllowRepeatDownloads);
        if (candidates.Count == 0)
        {
            Status = AllowRepeatDownloads ? "当前发现列表没有可加入的短剧。" : "当前已加载短剧均已下载；开启“允许重复下载”可再次下载。";
            return;
        }
        Status = $"正在准备批量下载：{candidates.Count} 部短剧…";
        await QueueDramasAsync(candidates, AllowRepeatDownloads);
        if (Dramas.Count < requested) Status += $" 发现页当前已加载 {Dramas.Count} 部，请点击“加载更多”后继续。";
        else if (!AllowRepeatDownloads && candidates.Count < requested) Status += $" 已跳过 {Dramas.Count - candidates.Count} 部已下载短剧。";
    }
    private void CardSelectionChanged(object? sender, PropertyChangedEventArgs e) { if (e.PropertyName == nameof(DramaCard.IsSelected)) SelectionChanged(); }
    public void SelectionChanged() { OnChanged(nameof(SelectedDramaCount)); OnChanged(nameof(SelectionSummary)); OnChanged(nameof(AnyDramaSelected)); }
    public void SelectAllDramas(bool selected) { foreach (var card in Dramas) card.IsSelected = selected; SelectionChanged(); }

    private async Task LoadBrowseAsync(string keyword)
    {
        if (SessionChanging) return;
        var term = keyword.Trim();
        if (term.Length > 0 && !ResultsMode) _shelfSnapshot = (Dramas.ToArray(), _cursor, HasMore);
        if (term.Length == 0) { ResultsMode = false; _shelfSnapshot = null; }
        else { ResultsMode = true; ResultsTitle = $"“{term}”的搜索结果"; }
        _searchTerm = term; FiltersOpen = false;
        var request = NewBrowseRequest(); BrowseBusy = true; BrowseError = ""; HasMore = false; _cursor = "";
        ReplaceDramas([]); Status = term.Length > 0 ? "正在搜索…" : "正在加载推荐…";
        try
        {
            CatalogPage page;
            if (term.Length > 0) page = new(await _provider.SearchAsync(term, request.Token), "", false);
            else
            {
                page = await _provider.BrowseAsync(CurrentQuery, "0", request.Token);
                if (page.Dramas.Count == 0 && !CurrentQuery.TagIds.Any(x => x != "0") && CurrentQuery.DateType == 0)
                { await Task.Delay(1500, request.Token); page = await _provider.BrowseAsync(CurrentQuery, "0", request.Token); }
            }
            if (request.Generation != _browseGeneration) return;
            AppendDramas(page.Dramas); _cursor = page.NextCursor; HasMore = page.HasMore;
            Status = Dramas.Count > 0 ? $"已加载 {Dramas.Count} 部短剧" : "没有找到短剧";
        }
        catch (OperationCanceledException) when (request.Token.IsCancellationRequested) { }
        catch (Exception ex) { if (request.Generation == _browseGeneration) { BrowseError = "内容加载失败：" + ex.Message; Status = BrowseError; } }
        finally { if (request.Generation == _browseGeneration) BrowseBusy = false; }
    }

    public async Task LoadMoreAsync()
    {
        if (BrowseBusy || !HasMore || ResultsMode || _browseCts is null) return;
        var generation = _browseGeneration; var token = _browseCts.Token; var cursor = _cursor;
        BrowseBusy = true;
        try
        {
            var page = await _provider.BrowseAsync(CurrentQuery, cursor, token);
            if (generation != _browseGeneration) return;
            var previousCount = Dramas.Count;
            AppendDramas(page.Dramas); _cursor = page.NextCursor; HasMore = page.HasMore && page.NextCursor != cursor && Dramas.Count > previousCount;
            BrowseError = ""; Status = $"已加载 {Dramas.Count} 部短剧";
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { }
        catch (Exception ex) { if (generation == _browseGeneration) { HasMore = false; BrowseError = "加载下一页失败：" + ex.Message; Status = BrowseError; } }
        finally { if (generation == _browseGeneration) BrowseBusy = false; }
    }

    public async Task SetShelfAsync(int shelf)
    {
        if (!Enum.IsDefined(typeof(CatalogShelf), shelf)) return;
        if (SelectedShelf == shelf && !ResultsMode) return;
        _settings.BrowseShelf = shelf; OnChanged(nameof(SelectedShelf)); OnChanged(nameof(CanFilter));
        Keyword = ""; await LoadBrowseAsync(""); await _store.SaveSettingsAsync(_settings);
    }
    public async Task SetRegionAsync(string code)
    {
        if (_settings.BrowseRegion == code || !Regions.Any(x => x.Code == code)) return;
        _settings.BrowseRegion = code; OnChanged(nameof(SelectedRegion)); _shelfSnapshot = null;
        if (!ResultsMode) await LoadBrowseAsync("");
        await _store.SaveSettingsAsync(_settings);
    }
    public async Task ToggleFiltersAsync()
    {
        FiltersOpen = !FiltersOpen;
        if (!FiltersOpen || FilterGroups.Count > 0) return;
        FilterStatus = "正在加载筛选条件…"; OnChanged(nameof(FilterStatus));
        try
        {
            var groups = await _provider.GetFiltersAsync();
            foreach (var group in groups) FilterGroups.Add(new(group, async () => await ReloadFiltersAsync()));
            FilterStatus = groups.Count > 0 ? "" : "暂无可用筛选条件。";
        }
        catch (Exception ex) { FilterStatus = "筛选加载失败：" + ex.Message; }
        OnChanged(nameof(FilterStatus));
    }
    private async Task ReloadFiltersAsync() { if (!CanFilter) return; await LoadBrowseAsync(""); FiltersOpen = true; }
    public async Task ClearFiltersAsync()
    {
        foreach (var group in FilterGroups) group.Reset();
        await ReloadFiltersAsync();
    }
    public async Task BackToShelfAsync()
    {
        Keyword = "";
        if (_shelfSnapshot is not { } snapshot) { await LoadBrowseAsync(""); return; }
        NewBrowseRequest(); ResultsMode = false; _searchTerm = ""; _shelfSnapshot = null; BrowseBusy = false; BrowseError = "";
        ReplaceDramas(snapshot.Items); _cursor = snapshot.Cursor; HasMore = snapshot.HasMore;
        Status = $"已恢复 {Dramas.Count} 部短剧";
    }
    public async Task ShowRelatedAsync(DramaCard drama)
    {
        if (!ResultsMode) _shelfSnapshot = (Dramas.ToArray(), _cursor, HasMore);
        ResultsMode = true; FiltersOpen = false; ResultsTitle = $"与《{drama.Name}》相似的短剧";
        var request = NewBrowseRequest(); BrowseBusy = true; BrowseError = ""; HasMore = false; ReplaceDramas([]);
        try { var cards = await _provider.GetRelatedAsync(drama, request.Token); if (request.Generation == _browseGeneration) AppendDramas(cards); }
        catch (OperationCanceledException) when (request.Token.IsCancellationRequested) { }
        catch (Exception ex) { if (request.Generation == _browseGeneration) BrowseError = "相似推荐加载失败：" + ex.Message; }
        finally { if (request.Generation == _browseGeneration) BrowseBusy = false; }
    }
    public Task<DramaDetail> GetDetailAsync(string id, CancellationToken ct = default) => _provider.ResolveAsync(id, ct);
    public async Task QueueDramasAsync(IEnumerable<DramaCard> dramas, bool repeat = false)
    {
        var cards = dramas.ToArray(); await _quickDownloadGate.WaitAsync();
        try
        {
            var added = 0; var failures = new List<string>();
            var repeatBatch = DateTime.Now.ToString("yyyyMMdd-HHmmss-fff") + "-" + Guid.NewGuid().ToString("N")[..6];
            foreach (var card in cards)
            {
                try
                {
                    if (!repeat && _downloadedDramaIds.Contains(card.Id)) continue;
                    Status = $"正在准备《{card.Name}》…";
                    var detail = await GetDetailAsync(card.Id);
                    var drama = detail.Drama with
                    {
                        CoverUrl = detail.Drama.CoverUrl ?? card.CoverUrl ?? card.ThumbUrl,
                        Description = string.IsNullOrWhiteSpace(detail.Drama.Description) ? card.Description : detail.Drama.Description
                    };
                    var folder = repeat ? Path.Combine(DownloadFolder, "重复下载", repeatBatch, SafeDramaFolder(card.Name, card.Id)) : null;
                    added += await QueueEpisodesAsync(drama, detail.Episodes, Quality, Codec, SubtitleLanguages, folder, repeat: repeat);
                    card.IsSelected = false;
                }
                catch (Exception ex) { failures.Add($"{card.Name}：{ex.Message}"); }
            }
            Status = $"已加入 {added} 集（{cards.Length} 部短剧），可到下载队列查看。" + (failures.Count > 0 ? $"{failures.Count} 部失败：{string.Join("；", failures)}" : "");
        }
        finally { _quickDownloadGate.Release(); }
    }

    private static string SafeDramaFolder(string name, string id)
    {
        var safe = string.Concat(name.Select(c => Path.GetInvalidFileNameChars().Contains(c) ? '_' : c)).Trim().TrimEnd('.');
        return safe.Length > 0 ? safe : id;
    }
}

public sealed class FilterGroupViewModel
{
    private readonly Action _changed;
    public string Title { get; }
    public bool IsRelease { get; }
    public string GroupKey { get; } = Guid.NewGuid().ToString("N");
    public IReadOnlyList<FilterChoiceViewModel> Options { get; }
    public CatalogFilter Selected => Options.FirstOrDefault(x => x.IsChecked)?.Option ?? Options[0].Option;
    public FilterGroupViewModel(CatalogFilterGroup group, Action changed)
    {
        Title = group.Title; IsRelease = group.IsRelease; _changed = changed;
        Options = group.Options.Select(x => new FilterChoiceViewModel(x, GroupKey, Select)).ToArray(); Reset();
    }
    private void Select(FilterChoiceViewModel choice) { foreach (var option in Options) option.SetChecked(option == choice); _changed(); }
    public void Reset() { for (var i = 0; i < Options.Count; i++) Options[i].SetChecked(i == 0); }
}
public sealed class FilterChoiceViewModel(CatalogFilter option, string groupKey, Action<FilterChoiceViewModel> select) : INotifyPropertyChanged
{
    private bool _checked;
    public CatalogFilter Option { get; } = option;
    public string GroupKey { get; } = groupKey;
    public bool IsChecked { get => _checked; set { if (value && !_checked) select(this); else if (!value) SetChecked(false); } }
    public void SetChecked(bool value) { _checked = value; PropertyChanged?.Invoke(this, new(nameof(IsChecked))); }
    public event PropertyChangedEventHandler? PropertyChanged;
}
