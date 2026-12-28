using System.ComponentModel;
using System.Windows;
using System.Windows.Input;
using ShortDramaCN.Services;

namespace ShortDramaCN;

public partial class LibrarySeriesWindow : Window
{
    private readonly MainViewModel _vm;
    private readonly LibraryItem _item;
    private bool _busy;
    public LibrarySeriesWindow(LibraryItem item, MainViewModel vm)
    {
        InitializeComponent(); _item = item; _vm = vm; DataContext = item; Title = item.Name;
        MergeButton.Content = item.HasMerged ? "重新合并" : "合并";
        EpisodesEmpty.Visibility = item.Episodes.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        _vm.PropertyChanged += ViewModelChanged;
        Closed += (_, _) => _vm.PropertyChanged -= ViewModelChanged;
    }
    private void ViewModelChanged(object? sender, PropertyChangedEventArgs e)
    { if (e.PropertyName == nameof(MainViewModel.LibraryMessage)) DetailStatus.Text = _vm.LibraryMessage; }
    private void Window_KeyDown(object sender, KeyEventArgs e) { if (e.Key == Key.Escape && !_busy) { e.Handled = true; Close(); } }
    private void Play_Click(object sender, RoutedEventArgs e) => _vm.PlayLibraryItem(_item);
    private void Preview_Click(object sender, RoutedEventArgs e)
    {
        var file = _item.PlayPath;
        if (file is null || !File.Exists(file)) { DetailStatus.Text = "没有可预览的视频文件。"; return; }
        new PreviewWindow(file) { Owner = this }.ShowDialog();
    }
    private async void Merge_Click(object sender, RoutedEventArgs e) => await QueueAsync(JobKind.Merge);
    private async void MergeH264_Click(object sender, RoutedEventArgs e) => await QueueAsync(JobKind.MergeH264);
    private async void Convert_Click(object sender, RoutedEventArgs e)
    {
        if (MessageBox.Show(this, $"将“{_item.Name}”转换为 H.264？\n\n副本将保存到 H264 子目录，原始文件保留。这会额外占用磁盘空间，且可能耗时较长。", "转 H.264", MessageBoxButton.OKCancel, MessageBoxImage.Information) == MessageBoxResult.OK) await QueueAsync(JobKind.Convert);
    }
    private async Task QueueAsync(JobKind kind)
    {
        try { await _vm.QueueLibraryOperationAsync(_item, kind, ConvertSpeed.SelectedValue as string ?? "quality"); }
        catch (Exception ex) { DetailStatus.Text = "任务入队失败：" + ex.Message; }
    }
    private async void Update_Click(object sender, RoutedEventArgs e)
    {
        if (_busy) return; _busy = true; LibraryDetailActions.IsEnabled = false;
        try { await _vm.RepairLibraryAsync(_item); }
        finally { _busy = false; LibraryDetailActions.IsEnabled = true; }
    }
    private void Open_Click(object sender, RoutedEventArgs e) => _vm.OpenLibraryFolder(_item);
    private void Delete_Click(object sender, RoutedEventArgs e)
    {
        if (_busy) return;
        if (MessageBox.Show(this, $"将“{_item.Name}”移入回收站？\n\n{_item.DetailMeta}", "删除短剧", MessageBoxButton.OKCancel, MessageBoxImage.Warning) == MessageBoxResult.OK && _vm.DeleteLibraryItem(_item)) Close();
    }
    private void Close_Click(object sender, RoutedEventArgs e) { if (!_busy) Close(); }
}
