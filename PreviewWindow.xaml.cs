using System.Windows;

namespace ShortDramaCN;

public partial class PreviewWindow : Window
{
    private readonly string _file;
    public PreviewWindow(string file)
    {
        InitializeComponent(); _file = file; Title = "预览 - " + Path.GetFileName(file);
        Loaded += (_, _) => { try { Player.Source = new Uri(_file); Player.Play(); } catch (Exception ex) { Message.Text = ex.Message; } };
        Closed += (_, _) => Player.Close();
        PreviewKeyDown += (_, e) => { if (e.Key == System.Windows.Input.Key.Escape) { e.Handled = true; Close(); } };
    }
    private void Player_MediaOpened(object sender, RoutedEventArgs e) => Message.Visibility = Visibility.Collapsed;
    private void Player_MediaFailed(object sender, ExceptionRoutedEventArgs e) { Message.Text = "无法播放此文件：" + e.ErrorException?.Message; Message.Visibility = Visibility.Visible; }
    private void Play_Click(object sender, RoutedEventArgs e) => Player.Play();
    private void Pause_Click(object sender, RoutedEventArgs e) => Player.Pause();
    private void Stop_Click(object sender, RoutedEventArgs e) => Player.Stop();
}
