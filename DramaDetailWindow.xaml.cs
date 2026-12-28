using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using ShortDramaCN.Services;

namespace ShortDramaCN;

public partial class DramaDetailWindow : Window
{
    private readonly MainViewModel _vm;
    private readonly CancellationTokenSource _closed = new();
    private DramaDetail? _detail;
    private bool _ready, _adding;
    public DramaCard Card { get; private set; }
    public bool RelatedRequested { get; private set; }
    public DramaDetailWindow(MainViewModel vm, DramaCard card, DramaDetail? initialDetail = null)
    {
        _vm = vm; Card = card; _detail = initialDetail; InitializeComponent(); DataContext = this; Title = card.Name;
        (vm.Quality == "720p" ? Q720 : vm.Quality == "540p" ? Q540 : Q1080).IsChecked = true;
        CHevc.IsChecked = true; _ready = true; UpdateCodec();
        if (vm.Codec.Replace(".", "").Equals("h264", StringComparison.OrdinalIgnoreCase) && CH264.IsEnabled) CH264.IsChecked = true;
    }
    private async void Detail_Loaded(object sender, RoutedEventArgs e)
    {
        try
        {
            _detail ??= await _vm.GetDetailAsync(Card.Id, _closed.Token);
            if (_closed.IsCancellationRequested) return;
            Card = _detail.Drama with { CoverUrl = _detail.Drama.CoverUrl ?? Card.CoverUrl, Description = string.IsNullOrWhiteSpace(_detail.Drama.Description) ? Card.Description : _detail.Drama.Description };
            DataContext = null; DataContext = this;
            EpisodeGrid.ItemsSource = _detail.Episodes;
            foreach (var ep in _detail.Episodes) ep.PropertyChanged += EpisodeChanged;
            AddButton.IsEnabled = true; UpdateCount();
            SubStatus.Text = "正在检测可用画质和字幕…";
            try
            {
                var probe = await EpisodeMetadataService.InspectAsync(_detail.Episodes, _vm.Settings, _closed.Token);
                if (_closed.IsCancellationRequested) return;
                if (probe.Heights.Count > 0)
                {
                    foreach (var (button, height) in new[] { (Q1080, 1080), (Q720, 720), (Q540, 540) })
                    { button.IsEnabled = probe.Heights.Contains(height); button.ToolTip = button.IsEnabled ? "已检测到此画质" : "抽样剧集未返回此画质"; }
                    if (!(Q1080.IsChecked == true && Q1080.IsEnabled || Q720.IsChecked == true && Q720.IsEnabled || Q540.IsChecked == true && Q540.IsEnabled))
                        (Q1080.IsEnabled ? Q1080 : Q720.IsEnabled ? Q720 : Q540).IsChecked = true;
                }
                SubLanguages.ItemsSource = probe.Subtitles;
                SubStatus.Text = probe.Subtitles.Count > 0 ? "字幕（可多选）" : "首集未返回可用字幕。";
            }
            catch (OperationCanceledException) when (_closed.IsCancellationRequested) { }
            catch (Exception ex) { if (!_closed.IsCancellationRequested) SubStatus.Text = "画质/字幕尚未验证：" + ex.Message; }
        }
        catch (OperationCanceledException) when (_closed.IsCancellationRequested) { }
        catch (Exception ex) { StatusText.Text = "剧集加载失败：" + ex.Message; SubStatus.Text = "请关闭后重试。"; }
    }
    private string Quality => Q720.IsChecked == true ? "720p" : Q540.IsChecked == true ? "540p" : "1080p";
    private void Quality_Changed(object sender, RoutedEventArgs e) { if (_ready) UpdateCodec(); }
    private void UpdateCodec() { CH264.IsEnabled = Q540.IsChecked == true; if (!CH264.IsEnabled) CHevc.IsChecked = true; }
    private void UpdateCount() { if (_detail is not null && !_adding) StatusText.Text = $"已选择 {_detail.Episodes.Count(x => x.Selected)} / {_detail.Episodes.Count} 集"; }
    private void EpisodeChanged(object? sender, PropertyChangedEventArgs e) => UpdateCount();
    private void All_Click(object sender, RoutedEventArgs e) { if (_detail is not null) foreach (var ep in _detail.Episodes) ep.Selected = true; }
    private void Clear_Click(object sender, RoutedEventArgs e) { if (_detail is not null) foreach (var ep in _detail.Episodes) ep.Selected = false; }
    private void Range_Click(object sender, RoutedEventArgs e)
    {
        var numbers = EpisodeSelection.ParseRange(RangeBox.Text);
        if (numbers is null) { StatusText.Text = "范围格式错误，请输入例如 1-20,25,30-32。"; return; }
        if (_detail is not null) foreach (var ep in _detail.Episodes) ep.Selected = numbers.Contains(ep.Number);
        UpdateCount();
    }
    private async void Add_Click(object sender, RoutedEventArgs e)
    {
        if (_detail is null || _adding) return;
        var episodes = _detail.Episodes.Where(x => x.Selected).ToArray();
        if (episodes.Length == 0) { StatusText.Text = "请至少选择一集。"; return; }
        var check = EnvironmentService.Check(_vm.Settings);
        if (!check.CookieReady || !check.YtDlpReady) { StatusText.Text = !check.CookieReady ? "请先在侧栏登录 TikTok 并保存会话。" : "请先在设置中配置下载工具。"; return; }
        _adding = true; AddButton.IsEnabled = false;
        try
        {
            var subtitles = SubLanguages.ItemsSource is IEnumerable<SubtitleChoice> languages ? string.Join(",", languages.Where(x => x.Selected).Select(x => x.Code)) : "";
            var added = await _vm.QueueEpisodesAsync(Card, episodes, Quality, CH264.IsChecked == true ? "H.264" : "HEVC", subtitles);
            if (added > 0) Close(); else StatusText.Text = "所选剧集和画质已在队列中。";
        }
        catch (Exception ex) { StatusText.Text = "加入队列失败：" + ex.Message; }
        finally { _adding = false; AddButton.IsEnabled = true; }
    }
    private async void Preview_Click(object sender, RoutedEventArgs e)
    {
        if (_detail is null || _detail.Episodes.Count == 0) { PreviewStatus.Text = "请等待剧集加载完成。"; return; }
        PreviewButton.IsEnabled = false;
        try
        {
            PreviewStatus.Text = "正在准备首集预览…";
            var path = await EpisodeMetadataService.DownloadPreviewAsync(_detail.Episodes[0].Id, _vm.Settings, _closed.Token);
            try { if (!_closed.IsCancellationRequested) new PreviewWindow(path) { Owner = this }.ShowDialog(); }
            finally { EpisodeMetadataService.TryRemovePreview(System.IO.Path.GetDirectoryName(path)!); }
        }
        catch (OperationCanceledException) when (_closed.IsCancellationRequested) { }
        catch (Exception ex) { if (!_closed.IsCancellationRequested) PreviewStatus.Text = "预览失败：" + ex.Message; }
        finally { if (!_closed.IsCancellationRequested) PreviewButton.IsEnabled = true; }
    }
    private void Related_Click(object sender, RoutedEventArgs e) { RelatedRequested = true; Close(); }
    private void Close_Click(object sender, RoutedEventArgs e) => Close();
    private void Detail_Closed(object? sender, EventArgs e)
    {
        _closed.Cancel();
        if (_detail is not null) foreach (var ep in _detail.Episodes) ep.PropertyChanged -= EpisodeChanged;
    }
}
