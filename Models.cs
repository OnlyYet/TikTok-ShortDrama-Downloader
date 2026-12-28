using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Runtime.CompilerServices;
using ShortDramaCN.Services;

namespace ShortDramaCN;

public sealed record DramaCard(string Id, string Name, string Description, string? CoverUrl, int EpisodeCount, long Views, string Author = "") : INotifyPropertyChanged
{
    private bool _isSelected;
    private bool _isDownloaded;
    public string? ThumbUrl { get; init; }
    public string FirstEpisodeId { get; init; } = "";
    public string AuthorUid { get; init; } = "";
    public long CreateTime { get; init; }
    public string Language { get; init; } = "";
    public string GridCoverUrl => ThumbUrl ?? CoverUrl ?? "";
    public string GridMeta => LocalizationService.IsEnglish
        ? $"{EpisodeCount} eps · {FormatViews(Views)} views"
        : $"{EpisodeCount} 集 · {FormatViews(Views)}次播放";
    public string EpisodeCountBadge => LocalizationService.IsEnglish ? $"{EpisodeCount} eps" : $"{EpisodeCount} 集";
    public string? WebUrl => FirstEpisodeId.Length > 0 && FirstEpisodeId.All(char.IsAsciiDigit)
        ? $"https://www.tiktok.com/@{(string.IsNullOrWhiteSpace(Author) ? "_" : Uri.EscapeDataString(Author))}/video/{FirstEpisodeId}" : null;
    public bool IsSelected { get => _isSelected; set { if (_isSelected == value) return; _isSelected = value; PropertyChanged?.Invoke(this, new(nameof(IsSelected))); } }
    public bool IsDownloaded { get => _isDownloaded; set { if (_isDownloaded == value) return; _isDownloaded = value; PropertyChanged?.Invoke(this, new(nameof(IsDownloaded))); } }
    public event PropertyChangedEventHandler? PropertyChanged;
    private static string FormatViews(long n) => LocalizationService.IsEnglish
        ? (n >= 1_000_000_000 ? $"{n / 1_000_000_000d:0.#}B" : n >= 1_000_000 ? $"{n / 1_000_000d:0.#}M" : n >= 1_000 ? $"{n / 1_000d:0.#}K" : n.ToString())
        : (n >= 100_000_000 ? $"{n / 100_000_000d:0.#}亿" : n >= 10_000 ? $"{n / 10_000d:0.#}万" : n.ToString());
}

public sealed class EpisodeItem : INotifyPropertyChanged
{
    private bool _selected = true;
    public required string Id { get; init; }
    public required int Number { get; init; }
    public string Description { get; init; } = "";
    public bool Selected { get => _selected; set { if (_selected == value) return; _selected = value; Changed(); } }
    public string Label => LocalizationService.IsEnglish ? $"Ep {Number:00}" : $"第 {Number:00} 集";
    public event PropertyChangedEventHandler? PropertyChanged;
    private void Changed([CallerMemberName] string? n = null) => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(n));
}

public sealed class DramaDetail
{
    public required DramaCard Drama { get; init; }
    public ObservableCollection<EpisodeItem> Episodes { get; } = [];
}

public enum JobState { Queued, Downloading, Done, Error, Canceled, Paused, Merging }
public enum JobKind { Episode, Merge, Convert, MergeH264 }

public sealed class DownloadJob : INotifyPropertyChanged
{
    private JobState _state = JobState.Queued;
    private double _progress;
    private string _message = LocalizationService.T("等待中", "Waiting");
    private string _speed = "";
    private string _eta = "", _outputPath = "", _actualQuality = "";
    private CancellationTokenSource? _cts;

    public required string DramaId { get; init; }
    public required string DramaName { get; init; }
    public required string EpisodeId { get; init; }
    public required int Number { get; init; }
    public string Quality { get; init; } = "best";
    public string Codec { get; init; } = "auto";
    public string SubtitleLanguages { get; init; } = "";
    public string? CoverUrl { get; init; }
    public string Description { get; init; } = "";
    public JobKind Kind { get; init; }
    public string SourceFolder { get; set; } = "";
    public string ConversionSpeed { get; init; } = "quality";
    public bool OverwriteExisting { get; init; }
    public int TotalEpisodes { get; init; }
    public long Views { get; init; }
    public long CreateTime { get; init; }
    public string Language { get; init; } = "";
    public string OperationLabel => Kind switch
    {
        JobKind.Merge => LocalizationService.T("合并", "Merge"),
        JobKind.Convert => LocalizationService.T("转 H.264", "Convert H.264"),
        JobKind.MergeH264 => LocalizationService.T("合并 H.264", "Merge H.264"),
        _ => LocalizationService.IsEnglish ? $"Ep {Number:00}" : $"第 {Number:00} 集"
    };
    public string Title => $"{DramaName} · {OperationLabel}";
    public JobState State { get => _state; set { _state = value; Changed(); Changed(nameof(StateText)); } }
    public double Progress { get => _progress; set { _progress = value; Changed(); } }
    public string Message { get => _message; set { _message = value; Changed(); } }
    public string Speed { get => _speed; set { _speed = value; Changed(); } }
    public string Eta { get => _eta; set { _eta = value; Changed(); } }
    public string OutputPath { get => _outputPath; set { _outputPath = value; Changed(); } }
    public string ActualQuality { get => _actualQuality; set { _actualQuality = value; Changed(); } }
    public string? LogPath { get; set; }
    public CancellationTokenSource? Cancellation { get => _cts; set => _cts = value; }
    public string StateText => State switch
    {
        JobState.Queued => LocalizationService.T("排队中", "Queued"),
        JobState.Downloading => LocalizationService.T("下载中", "Downloading"),
        JobState.Merging => Kind == JobKind.Convert ? LocalizationService.T("转码中", "Converting") : LocalizationService.T("合并中", "Merging"),
        JobState.Done => LocalizationService.T("已完成", "Done"),
        JobState.Error => LocalizationService.T("失败", "Failed"),
        JobState.Canceled => LocalizationService.T("已取消", "Canceled"),
        _ => LocalizationService.T("等待恢复", "Paused")
    };
    public event PropertyChangedEventHandler? PropertyChanged;
    private void Changed([CallerMemberName] string? n = null) => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(n));
}

public sealed class AppSettings
{
    public string DownloadFolder { get; set; } = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyVideos), "短剧下载");
    public string LibraryFolder { get; set; } = "";
    public string YtDlpPath { get; set; } = "";
    public string FfmpegPath { get; set; } = "";
    public string CookieFile { get; set; } = "";
    public string Quality { get; set; } = "1080p";
    public string Codec { get; set; } = "HEVC";
    public int MaxConcurrent { get; set; } = 4;
    public int MaxSeries { get; set; } = 2;
    public bool DarkMode { get; set; } = true;
    public string Language { get; set; } = "";
    public int BrowseShelf { get; set; } = 10;
    public string BrowseRegion { get; set; } = "auto";
    public int BatchDownloadCount { get; set; } = 10;
    public bool AllowRepeatDownloads { get; set; }
}
