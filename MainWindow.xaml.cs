using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Diagnostics;
using ShortDramaCN.Services;

namespace ShortDramaCN;

public partial class MainWindow : Window
{
    private readonly MainViewModel _vm;
    private readonly bool _initializeOnLoad;
    private readonly Dictionary<string, UIElement> _pages;
    private bool _uiReady, _openingDetail, _closing, _closeReady;
    private double _shelfOffset;
    private TikTokWebViewDramaProvider? _webProvider;
    public MainWindow() : this(new MainViewModel(), true) { }
    public MainWindow(MainViewModel viewModel, bool initializeOnLoad)
    {
        _vm = viewModel; _initializeOnLoad = initializeOnLoad;
        InitializeComponent();
        DataContext = _vm;
        _pages = new() { ["发现"] = BrowsePage, ["下载"] = DownloadPage, ["队列"] = QueuePage, ["媒体库"] = LibraryPage, ["设置"] = SettingsPage };
        _vm.PropertyChanged += ViewModel_Changed;
        _vm.Dramas.CollectionChanged += (_, _) => UpdateBrowseMessage();
        _uiReady = true;
        ShowPage("发现");
    }

    private async void Window_Loaded(object sender, RoutedEventArgs e)
    {
        if (!_initializeOnLoad) return;
        await _vm.InitializeAsync(loadBrowse: false);
        _vm.Status = "正在建立 TikTok 浏览器会话…";
        string? webViewError = null;
        try
        {
            _webProvider = new TikTokWebViewDramaProvider(ContentBrowser);
            _webProvider.SetCookieFile(_vm.CookieFile);
            _vm.SetProvider(_webProvider);
            await _webProvider.InitializeAsync();
        }
        catch (Exception ex) { webViewError = ex.Message; }
        await _vm.SearchAsync(""); ShowPage(_vm.HasRecoveredQueue ? "队列" : _vm.SelectedPage);
        if (webViewError is not null && _vm.Dramas.Count == 0)
            _vm.Status += $"（浏览器会话初始化失败：{webViewError}）";
    }
    private void Minimize_Click(object sender, RoutedEventArgs e) => System.Windows.SystemCommands.MinimizeWindow(this);
    private void MaximizeRestore_Click(object sender, RoutedEventArgs e)
    {
        if (WindowState == WindowState.Maximized) System.Windows.SystemCommands.RestoreWindow(this);
        else System.Windows.SystemCommands.MaximizeWindow(this);
    }
    private void CloseWindow_Click(object sender, RoutedEventArgs e) => System.Windows.SystemCommands.CloseWindow(this);
    private void MainWindow_StateChanged(object? sender, EventArgs e)
    {
        if (MaximizeButton is null) return;
        var maximized = WindowState == WindowState.Maximized;
        MaximizeButton.Content = maximized ? "\uE923" : "\uE922";
        MaximizeButton.ToolTip = maximized ? "还原" : "最大化";
    }
    private async void Window_Closing(object? sender, CancelEventArgs e)
    {
        if (_closeReady) return;
        e.Cancel = true;
        if (_closing) return;
        _closing = true;
        try { await _vm.ShutdownAsync(); _vm.PropertyChanged -= ViewModel_Changed; ContentBrowser.Dispose(); _closeReady = true; Close(); }
        catch (Exception ex) { _closing = false; _vm.Status = "保存退出状态失败：" + ex.Message; }
    }
    private void Nav_Click(object sender, RoutedEventArgs e) { if (sender is Button b && b.Tag is string page) { if (page == "媒体库") _vm.ScanLibrary(); ShowPage(page); } }
    private void ShowPage(string page)
    {
        if (!_pages.ContainsKey(page)) return;
        var enteringSettings = page == "设置" && SettingsPage.Visibility != Visibility.Visible;
        foreach (var p in _pages.Values) p.Visibility = Visibility.Collapsed;
        _pages[page].Visibility = Visibility.Visible;
        PageHeader.Visibility = page is "发现" or "下载" or "队列" or "媒体库" ? Visibility.Collapsed : Visibility.Visible;
        foreach (var button in new[] { NavBrowse, NavDownload, NavQueue, NavLibrary, NavSettings })
        { if (button.Tag?.ToString() == page) button.SetResourceReference(BackgroundProperty, "Panel2"); else button.Background = Brushes.Transparent; button.FontWeight = button.Tag?.ToString() == page ? FontWeights.SemiBold : FontWeights.Normal; }
        if (_vm.SelectedPage != page) _vm.SelectedPage = page;
        if (enteringSettings) _ = _vm.RefreshSettingsPageAsync();
    }
    private void ViewModel_Changed(object? sender, PropertyChangedEventArgs e)
    {
        if (!_uiReady) return;
        if (e.PropertyName == nameof(MainViewModel.CookieFile)) _webProvider?.SetCookieFile(_vm.CookieFile);
        if (e.PropertyName == nameof(MainViewModel.SelectedPage)) ShowPage(_vm.SelectedPage);
        if (e.PropertyName is nameof(MainViewModel.BrowseBusy) or nameof(MainViewModel.BrowseError) or nameof(MainViewModel.BrowseMessage))
        {
            UpdateBrowseMessage();
            if (!_vm.BrowseBusy) Dispatcher.BeginInvoke(new Action(async () => await FillViewportAsync()));
        }
    }
    private void UpdateBrowseMessage() { if (_uiReady) BrowseMessagePanel.Visibility = _vm.Dramas.Count == 0 ? Visibility.Visible : Visibility.Collapsed; }
    private async Task FillViewportAsync()
    {
        if (BrowsePage.IsVisible && PosterScroll.ActualHeight > 0 && PosterScroll.ScrollableHeight - PosterScroll.VerticalOffset < 700)
            await _vm.LoadMoreAsync();
    }
    private async Task SearchBrowseAsync()
    {
        if (!_vm.ResultsMode) _shelfOffset = PosterScroll.VerticalOffset;
        await _vm.SearchAsync(_vm.Keyword); PosterScroll.ScrollToTop();
    }
    private async void Search_Click(object sender, RoutedEventArgs e) => await SearchBrowseAsync();
    private async void SearchBox_KeyDown(object sender, KeyEventArgs e) { if (e.Key == Key.Enter) { e.Handled = true; if (string.IsNullOrWhiteSpace(_vm.Keyword)) await ReturnToShelfAsync(); else await SearchBrowseAsync(); } }
    private async void Shelf_Checked(object sender, RoutedEventArgs e) { if (_uiReady && sender is RadioButton { Tag: string tag } && int.TryParse(tag, out var shelf)) { PosterScroll.ScrollToTop(); await _vm.SetShelfAsync(shelf); } }
    private async void Region_Changed(object sender, SelectionChangedEventArgs e) { if (_uiReady && RegionBox.SelectedValue is string code) { _shelfOffset = 0; await _vm.SetRegionAsync(code); } }
    private async void Filters_Click(object sender, RoutedEventArgs e) => await _vm.ToggleFiltersAsync();
    private async void ClearFilters_Click(object sender, RoutedEventArgs e) => await _vm.ClearFiltersAsync();
    private async void BackToShelf_Click(object sender, RoutedEventArgs e) => await ReturnToShelfAsync();
    private async Task ReturnToShelfAsync() { await _vm.BackToShelfAsync(); _ = Dispatcher.BeginInvoke(new Action(() => PosterScroll.ScrollToVerticalOffset(_shelfOffset))); }
    private async void Posters_ScrollChanged(object sender, ScrollChangedEventArgs e) { if (_uiReady) await FillViewportAsync(); }
    private async void LoadMore_Click(object sender, RoutedEventArgs e) => await _vm.LoadMoreAsync();
    private async void ReloadBrowse_Click(object sender, RoutedEventArgs e) => await _vm.SearchAsync(_vm.Keyword);
    private static DramaCard? DramaOf(object sender)
    {
        if (sender is FrameworkElement { DataContext: DramaCard card }) return card;
        return sender is MenuItem { Parent: ContextMenu { PlacementTarget: FrameworkElement { DataContext: DramaCard menuCard } } } ? menuCard : null;
    }
    private async Task ShowDetailAsync(DramaCard card, DramaDetail? initialDetail = null)
    {
        if (_openingDetail) return;
        _openingDetail = true;
        try
        {
            var detail = new DramaDetailWindow(_vm, card, initialDetail) { Owner = this }; detail.ShowDialog();
            if (detail.RelatedRequested) await ShowRelatedAsync(card);
        }
        catch (Exception ex) { _vm.Status = "打开详情失败：" + ex.Message; }
        finally { _openingDetail = false; }
    }
    private async void Card_Click(object sender, RoutedEventArgs e)
    {
        if (DramaOf(sender) is not { } card) return;
        if (_vm.SelectedPage == "发现" && (_vm.AnyDramaSelected || Keyboard.Modifiers.HasFlag(ModifierKeys.Control))) card.IsSelected = !card.IsSelected;
        else await ShowDetailAsync(card);
    }
    private async void CardOpen_Click(object sender, RoutedEventArgs e) { if (DramaOf(sender) is { } card) await ShowDetailAsync(card); }
    private void SelectDrama_Click(object sender, RoutedEventArgs e) { e.Handled = true; if (DramaOf(sender) is { } card) card.IsSelected = !card.IsSelected; }
    private void CardContextMenu_Opening(object sender, ContextMenuEventArgs e)
    {
        if (sender is FrameworkElement { ContextMenu: { } menu } && menu.Items.Count > 2 && menu.Items[2] is MenuItem select)
            select.Visibility = _vm.SelectedPage == "发现" ? Visibility.Visible : Visibility.Collapsed;
    }
    private async void QuickDownload_Click(object sender, RoutedEventArgs e) { e.Handled = true; if (DramaOf(sender) is { } card) await QueueCardsAsync([card]); }
    private async void DownloadSelection_Click(object sender, RoutedEventArgs e) => await QueueCardsAsync(_vm.Dramas.Where(x => x.IsSelected).ToArray());
    private async void BatchDownload_Click(object sender, RoutedEventArgs e)
    {
        var check = EnvironmentService.Check(_vm.Settings);
        if (!check.CookieReady || !check.YtDlpReady) { _vm.Status = !check.CookieReady ? "请先登录 TikTok 并保存会话。" : "请先在设置中配置下载工具。"; return; }
        try { await _vm.QueueBatchDramasAsync(); }
        catch (Exception ex) { _vm.Status = "批量加入队列失败：" + ex.Message; }
    }
    private void ClearSelection_Click(object sender, RoutedEventArgs e) => _vm.SelectAllDramas(false);
    private async Task QueueCardsAsync(IEnumerable<DramaCard> cards)
    {
        var check = EnvironmentService.Check(_vm.Settings);
        if (!check.CookieReady || !check.YtDlpReady) { _vm.Status = !check.CookieReady ? "请先登录 TikTok 并保存会话。" : "请先在设置中配置下载工具。"; return; }
        try { await _vm.QueueDramasAsync(cards, _vm.AllowRepeatDownloads); }
        catch (Exception ex) { _vm.Status = "加入队列失败：" + ex.Message; }
    }
    private async Task ShowRelatedAsync(DramaCard card)
    {
        if (!_vm.ResultsMode) _shelfOffset = PosterScroll.VerticalOffset;
        ShowPage("发现"); await _vm.ShowRelatedAsync(card); PosterScroll.ScrollToTop();
    }
    private async void Related_Click(object sender, RoutedEventArgs e) { if (DramaOf(sender) is { } card) await ShowRelatedAsync(card); }
    private void OpenWeb_Click(object sender, RoutedEventArgs e)
    {
        var url = DramaOf(sender)?.WebUrl;
        if (url is null) { _vm.Status = "此短剧没有返回首集链接。"; return; }
        try { Process.Start(new ProcessStartInfo(url) { UseShellExecute = true }); } catch (Exception ex) { _vm.Status = "打开浏览器失败：" + ex.Message; }
    }
    private void CopyLink_Click(object sender, RoutedEventArgs e)
    {
        if (DramaOf(sender)?.WebUrl is not { } url) { _vm.Status = "此短剧没有返回首集链接。"; return; }
        try { Clipboard.SetText(url); _vm.Status = "链接已复制。"; } catch (Exception ex) { _vm.Status = "复制失败：" + ex.Message; }
    }
    private async void Window_KeyDown(object sender, KeyEventArgs e)
    {
        if (_vm.SelectedPage != "发现") return;
        if (Keyboard.Modifiers.HasFlag(ModifierKeys.Control) && e.Key == Key.F) { SearchBox.Focus(); SearchBox.SelectAll(); e.Handled = true; }
        else if (Keyboard.Modifiers.HasFlag(ModifierKeys.Control) && e.Key == Key.A && Keyboard.FocusedElement is not TextBox) { _vm.SelectAllDramas(true); e.Handled = true; }
        else if (e.Key == Key.Escape)
        { e.Handled = true; if (_vm.AnyDramaSelected) _vm.SelectAllDramas(false); else if (_vm.ResultsMode) await ReturnToShelfAsync(); else _vm.FiltersOpen = false; }
    }
    private async void Resolve_Click(object sender, RoutedEventArgs e)
    {
        if (!EnvironmentService.Check(_vm.Settings).CookieReady) { _vm.ShowInputMessage("请先到设置中登录 TikTok 并保存 Cookie。"); return; }
        if (await _vm.ParseDownloadInputAsync() is { } detail) await ShowDetailAsync(detail.Drama, detail);
    }
    private void ResolveBox_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter && !Keyboard.Modifiers.HasFlag(ModifierKeys.Shift))
        { e.Handled = true; Resolve_Click(sender, e); }
    }
    private void ClearInput_Click(object sender, RoutedEventArgs e) => _vm.ClearInputResults();
    private async void QuickInputDownload_Click(object sender, RoutedEventArgs e)
    {
        e.Handled = true;
        if (DramaOf(sender) is { } card) await _vm.QueueInputDramasAsync([card]);
    }
    private async void BatchAdd_Click(object sender, RoutedEventArgs e)
    {
        if (_vm.InputCanDownloadAll) await _vm.QueueInputDramasAsync(_vm.InputResults.ToArray(), showQueueAfter: true);
    }
    private async void CancelQueueGroup_Click(object sender, RoutedEventArgs e)
    { if ((sender as FrameworkElement)?.DataContext is QueueGroupViewModel group) await QueueActionAsync(() => _vm.CancelGroupAsync(group)); }
    private async void RetryQueueGroup_Click(object sender, RoutedEventArgs e)
    { if ((sender as FrameworkElement)?.DataContext is QueueGroupViewModel group) await QueueActionAsync(() => _vm.RetryGroupAsync(group)); }
    private void OpenQueueGroup_Click(object sender, RoutedEventArgs e)
    { if ((sender as FrameworkElement)?.DataContext is QueueGroupViewModel group) _vm.OpenQueueGroup(group); }
    private void OpenQueueLog_Click(object sender, RoutedEventArgs e) => _vm.OpenSelectedJobLog((sender as FrameworkElement)?.DataContext as DownloadJob);
    private async void ClearQueue_Click(object sender, RoutedEventArgs e) => await QueueActionAsync(_vm.ClearQueueAsync);
    private async void ResumeQueue_Click(object sender, RoutedEventArgs e) => await QueueActionAsync(_vm.ResumeRecoveredAsync);
    private async void DiscardQueue_Click(object sender, RoutedEventArgs e) => await QueueActionAsync(_vm.DiscardRecoveredAsync);
    private async Task QueueActionAsync(Func<Task> action)
    { try { await action(); } catch (Exception ex) { _vm.Status = "队列操作失败：" + ex.Message; } }
    private static LibraryItem? LibraryOf(object sender) => (sender as FrameworkElement)?.DataContext as LibraryItem;
    private void LibraryCard_Click(object sender, RoutedEventArgs e)
    {
        if (LibraryOf(sender) is not { } item) return;
        if (_vm.LibrarySelectMode) { _vm.ToggleLibraryItem(item); return; }
        new LibrarySeriesWindow(item, _vm) { Owner = this }.ShowDialog(); _vm.ScanLibrary();
    }
    private void LibraryPlay_Click(object sender, RoutedEventArgs e) { if (LibraryOf(sender) is { } item) _vm.PlayLibraryItem(item); }
    private void LibraryOpen_Click(object sender, RoutedEventArgs e) { if (LibraryOf(sender) is { } item) _vm.OpenLibraryFolder(item); }
    private async void LibraryUpdate_Click(object sender, RoutedEventArgs e) { if (LibraryOf(sender) is { } item) await _vm.RepairLibraryAsync(item); }
    private async void LibraryMerge_Click(object sender, RoutedEventArgs e) { if (LibraryOf(sender) is { } item) await LibraryActionAsync(() => _vm.QueueLibraryOperationAsync(item, JobKind.Merge)); }
    private async void LibraryConvert_Click(object sender, RoutedEventArgs e)
    {
        if (LibraryOf(sender) is not { } item) return;
        if (MessageBox.Show(this, $"将“{item.Name}”转换为 H.264？\n\n副本保存在 H264 子目录，原始文件保留，会额外占用磁盘空间。", "转 H.264", MessageBoxButton.OKCancel, MessageBoxImage.Information) == MessageBoxResult.OK)
            await LibraryActionAsync(() => _vm.QueueLibraryOperationAsync(item, JobKind.Convert));
    }
    private void LibraryDelete_Click(object sender, RoutedEventArgs e)
    {
        if (LibraryOf(sender) is { } item && MessageBox.Show(this, $"将“{item.Name}”移入回收站？", "删除短剧", MessageBoxButton.OKCancel, MessageBoxImage.Warning) == MessageBoxResult.OK) _vm.DeleteLibraryItem(item);
    }
    private void LibraryContextSelect_Click(object sender, RoutedEventArgs e) { if (LibraryOf(sender) is { } item) _vm.SelectLibraryItem(item); }
    private void ToggleLibrarySelection_Click(object sender, RoutedEventArgs e) => _vm.ToggleLibrarySelection();
    private void LibrarySort_Click(object sender, RoutedEventArgs e) => _vm.CycleLibrarySort();
    private void SelectAllLibrary_Click(object sender, RoutedEventArgs e) => _vm.SelectLibraryItems(true);
    private void ClearLibrarySelection_Click(object sender, RoutedEventArgs e) => _vm.SelectLibraryItems(false);
    private void OpenLibraryRoot_Click(object sender, RoutedEventArgs e) => _vm.OpenLibraryFolder();
    private async void BulkLibraryMerge_Click(object sender, RoutedEventArgs e) => await LibraryActionAsync(_vm.QueueSelectedLibraryMergesAsync);
    private async void BulkLibraryUpdate_Click(object sender, RoutedEventArgs e) => await _vm.RepairSelectedLibraryAsync();
    private void BulkLibraryDelete_Click(object sender, RoutedEventArgs e)
    {
        var items = _vm.LibraryItems.Where(i => i.IsSelected).ToArray();
        if (items.Length == 0) { _vm.Status = "请先选择短剧。"; return; }
        if (MessageBox.Show(this, $"将所选 {items.Length} 部短剧及其文件移入回收站？", "批量删除", MessageBoxButton.OKCancel, MessageBoxImage.Warning) != MessageBoxResult.OK) return;
        var count = items.Count(_vm.DeleteLibraryItem); _vm.Status = $"已移入回收站 {count} 部，共选择 {items.Length} 部。";
    }
    private async Task LibraryActionAsync(Func<Task> action)
    { try { await action(); } catch (Exception ex) { _vm.Status = "媒体库操作失败：" + ex.Message; } }
    private void SaveSettings_Click(object sender, RoutedEventArgs e) => _ = _vm.SaveSettingsAsync();
    private void ChooseDownload_Click(object sender, RoutedEventArgs e) => _vm.BrowseFor("folder");
    private void OpenFolder_Click(object sender, RoutedEventArgs e) => _vm.OpenVideoFolder();
    private void ChooseYt_Click(object sender, RoutedEventArgs e) => _vm.BrowseFor("yt");
    private void ChooseFfmpeg_Click(object sender, RoutedEventArgs e) => _vm.BrowseFor("ffmpeg");
    private void ChooseCookie_Click(object sender, RoutedEventArgs e) => _vm.BrowseFor("cookie");
    private async void Login_Click(object sender, RoutedEventArgs e)
    {
        if (!_vm.CanChangeSession()) return;
        var window = new LoginWindow { Owner = this };
        var result = window.ShowDialog();
        if (result == true || window.SessionSaved) await SettingsActionAsync(async () => { _vm.CookieFile = window.CookiePath; await _vm.SaveSettingsAsync(); await _vm.RefreshSettingsPageAsync(); _vm.Status = "TikTok Cookie 已保存，后续请求会使用登录会话。"; });
    }
    private Func<Task>? BrowserSignOut => _webProvider is null ? null : () => _webProvider.SignOutAsync();
    private async void SwitchAccount_Click(object sender, RoutedEventArgs e)
    { if (await _vm.LogoutSettingsAsync(BrowserSignOut)) Login_Click(sender, e); }
    private async void Logout_Click(object sender, RoutedEventArgs e) => await _vm.LogoutSettingsAsync(BrowserSignOut);
    private async void ClearCache_Click(object sender, RoutedEventArgs e) => await _vm.ClearSettingsCacheAsync();
    private async void ResetSettings_Click(object sender, RoutedEventArgs e)
    {
        if (!_vm.CanChangeSession()) return;
        if (MessageBox.Show(this, "恢复默认设置？\n\n此操作会退出 TikTok 账号，并清理缓存和设置。\n已下载的视频、封面、简介和队列记录会保留。", "恢复默认设置", MessageBoxButton.YesNo, MessageBoxImage.Warning) != MessageBoxResult.Yes) return;
        await SettingsActionAsync(async () => await _vm.ResetSettingsAsync(BrowserSignOut));
    }
    private async Task SettingsActionAsync(Func<Task> action)
    { try { await action(); } catch (Exception ex) { _vm.Status = "设置操作失败：" + ex.Message; } }
    private void OpenLibraryFolder_Click(object sender, RoutedEventArgs e)
    { try { Directory.CreateDirectory(_vm.LibraryRoot); Process.Start(new ProcessStartInfo(_vm.LibraryRoot) { UseShellExecute = true }); } catch (Exception ex) { _vm.Status = "打开媒体库失败：" + ex.Message; } }
    private void Notices_Click(object sender, RoutedEventArgs e) => _vm.OpenThirdPartyNotices();
    private async void TestConnection_Click(object sender, RoutedEventArgs e) => await _vm.TestConnectionAsync();
    private void CheckEnvironment_Click(object sender, RoutedEventArgs e) => _vm.CheckEnvironment();
}
