using System.Globalization;
using System.Windows;

namespace ShortDramaCN.Services;

public static class LocalizationService
{
    public static string CurrentLanguage { get; private set; } = "zh-CN";
    public static bool IsEnglish => string.Equals(CurrentLanguage, "en-US", StringComparison.OrdinalIgnoreCase);
    public static event EventHandler? LanguageChanged;

    public static string T(string zh, string en) => IsEnglish ? en : zh;

    public static string Normalize(string? language)
    {
        if (string.IsNullOrWhiteSpace(language))
            return CultureInfo.CurrentUICulture.TwoLetterISOLanguageName.Equals("zh", StringComparison.OrdinalIgnoreCase) ? "zh-CN" : "en-US";
        return language.StartsWith("en", StringComparison.OrdinalIgnoreCase) ? "en-US" : "zh-CN";
    }

    private static readonly (string Key, string Zh, string En)[] Strings =
    [
        // Window chrome & navigation
        ("Str.AppTitle", "短剧下载器", "ShortDrama Downloader"),
        ("Str.Minimize", "最小化", "Minimize"),
        ("Str.Maximize", "最大化", "Maximize"),
        ("Str.Restore", "还原", "Restore"),
        ("Str.Close", "关闭", "Close"),
        ("Str.NavBrowse", "▏  发现", "▏  Discover"),
        ("Str.NavDownload", "↓  解析与下载", "↓  Parse & Download"),
        ("Str.NavQueue", "☷  下载队列", "☷  Queue"),
        ("Str.NavLibrary", "▣  媒体库", "▣  Library"),
        ("Str.NavSettings", "⚙  设置", "⚙  Settings"),
        ("Str.ViewQueue", "查看队列 →", "View Queue →"),

        // Browse page & poster cards
        ("Str.BrowseTitle", "发现", "Discover"),
        ("Str.BrowseSearchPlaceholder", "⌕  搜索短剧，按 Enter", "⌕  Search dramas, press Enter"),
        ("Str.BrowseSearchTooltip", "搜索短剧，按 Enter 搜索；清空后按 Enter 返回", "Search dramas (press Enter); clear and press Enter to return"),
        ("Str.BatchCountLabel", "部数", "Count"),
        ("Str.BatchCountTooltip", "输入要下载的短剧部数（1–500）", "Number of dramas to download (1–500)"),
        ("Str.AllowRepeat", "允许重复", "Allow repeats"),
        ("Str.AllowRepeatTooltip", "开启后重复下载会另存到独立文件夹，不覆盖原文件", "Save repeated downloads to a separate folder without overwriting"),
        ("Str.BatchDownload", "下载指定部数", "Batch Download"),
        ("Str.BatchDownloadTooltip", "按发现列表顺序下载指定部数", "Download the specified number of dramas in list order"),
        ("Str.ShelfAll", "全部", "All"),
        ("Str.ShelfHot", "热门", "Popular"),
        ("Str.ShelfNew", "新上架", "New"),
        ("Str.ShelfUpdated", "最近更新", "Updated"),
        ("Str.ClearFilters", "清空筛选", "Clear Filters"),
        ("Str.Filters", "☷  筛选", "☷  Filters"),
        ("Str.Back", "← 返回", "← Back"),
        ("Str.LoadMore", "加载更多", "Load More"),
        ("Str.Reload", "重新加载", "Reload"),
        ("Str.DownloadSelected", "下载所选", "Download Selected"),
        ("Str.ClearSelection", "取消选择", "Clear Selection"),
        ("Str.NoCover", "暂无封面", "No Cover"),
        ("Str.DownloadedBadge", "✓ 已下载", "✓ Downloaded"),
        ("Str.SelectDramaTooltip", "选择短剧", "Select drama"),
        ("Str.QuickDownloadTooltip", "按默认画质下载全部剧集", "Download all episodes with default quality"),
        ("Str.QuickBestTooltip", "以最佳画质下载全部剧集", "Download all episodes in best quality"),
        ("Str.MenuOpenDetail", "打开详情", "Open Details"),
        ("Str.MenuDownloadAll", "下载全部剧集", "Download All Episodes"),
        ("Str.MenuToggleSelect", "选择 / 取消选择", "Select / Deselect"),
        ("Str.MenuRelated", "更多相似短剧", "More Similar Dramas"),
        ("Str.MenuOpenTikTok", "在 TikTok 中打开", "Open on TikTok"),
        ("Str.MenuCopyLink", "复制链接", "Copy Link"),

        // Parse & Download page
        ("Str.ResolvePlaceholder", "搜索短剧名称，或粘贴 TikTok 链接（多项可分行）", "Search drama title, or paste TikTok links (one per line)"),
        ("Str.ResolveTooltip", "Enter 搜索 / 解析；Shift+Enter 换行。支持短剧、视频、主页链接和多项输入。", "Enter to search/parse; Shift+Enter for new line. Supports drama, video, and profile links."),
        ("Str.ResolveButton", "搜索 / 解析", "Search / Parse"),
        ("Str.ClearResults", "清除结果", "Clear Results"),
        ("Str.PastedLinks", "已粘贴的链接", "Pasted Links"),
        ("Str.DownloadAll", "下载全部", "Download All"),

        // Queue page
        ("Str.QueueTitle", "下载队列", "Download Queue"),
        ("Str.ClearAll", "清空全部", "Clear All"),
        ("Str.ResumeTitle", "继续上次任务？", "Resume previous tasks?"),
        ("Str.ResumeAll", "全部继续", "Resume All"),
        ("Str.Discard", "丢弃", "Discard"),
        ("Str.ConfigureTools", "配置工具", "Configure Tools"),
        ("Str.Open", "打开", "Open"),
        ("Str.Retry", "重试", "Retry"),
        ("Str.CancelSeriesTooltip", "取消这部短剧的未完成任务", "Cancel unfinished tasks for this drama"),
        ("Str.EpisodesAndLogs", "剧集与日志", "Episodes & Logs"),
        ("Str.Log", "日志", "Log"),
        ("Str.QueueEmptyTitle", "还没有下载任务", "No download tasks yet"),
        ("Str.QueueEmptyHint", "在发现页选择短剧，或粘贴链接开始下载", "Pick a drama in Discover or paste links to start downloading"),
        ("Str.GoDiscover", "去发现短剧", "Browse Dramas"),

        // Library page
        ("Str.LibraryTitle", "媒体库", "Library"),
        ("Str.OpenFolder", "打开目录", "Open Folder"),
        ("Str.Update", "更新", "Update"),
        ("Str.Merge", "合并", "Merge"),
        ("Str.Delete", "删除", "Delete"),
        ("Str.SelectAll", "全选", "Select All"),
        ("Str.Clear", "清空", "Clear"),
        ("Str.Play", "播放", "Play"),
        ("Str.ConvertH264", "转 H.264", "Convert H.264"),
        ("Str.DeleteEllipsis", "删除…", "Delete…"),
        ("Str.Select", "选择", "Select"),
        ("Str.LibraryEmptyTitle", "还没有下载的短剧", "No downloaded dramas yet"),
        ("Str.LibraryEmptyHint", "下载完成后会在这里按短剧展示", "Completed downloads will appear here grouped by drama"),

        // Settings page
        ("Str.SettingsAccountSection", "TIKTOK 账号", "TIKTOK ACCOUNT"),
        ("Str.LoginTikTok", "登录 TikTok", "Sign in to TikTok"),
        ("Str.SwitchAccount", "切换账号", "Switch Account"),
        ("Str.Logout", "退出登录", "Sign Out"),
        ("Str.SettingsDownloadSection", "下载", "DOWNLOAD"),
        ("Str.ConcurrentSeries", "同时下载的短剧", "Concurrent Dramas"),
        ("Str.ConcurrentSeriesHint", "同一时间处理的短剧数量。", "Number of dramas processed simultaneously."),
        ("Str.ConcurrentEpisodes", "每部短剧并发集数", "Concurrent Episodes per Drama"),
        ("Str.DefaultQualityCodec", "默认画质与编码", "Default Quality & Codec"),
        ("Str.DefaultQualityCodecHint", "新下载默认使用；720p / 1080p 仅提供 HEVC，H.264 最高为 540p。", "Default for new downloads; 720p/1080p use HEVC, H.264 is up to 540p."),
        ("Str.DownloadFolder", "下载目录", "Download Folder"),
        ("Str.ChangeEllipsis", "更改…", "Change…"),
        ("Str.SettingsStorageSection", "存储", "STORAGE"),
        ("Str.MediaLibrary", "媒体库", "Media Library"),
        ("Str.OpenLibraryFolder", "打开文件夹", "Open Folder"),
        ("Str.ClearCache", "清理缓存", "Clear Cache"),
        ("Str.ResetSettings", "恢复默认设置", "Reset to Defaults"),
        ("Str.ResetSettingsHint", "退出账号，清理缓存与设置。已下载的视频、封面和简介会保留。", "Sign out and clear cache & settings. Downloaded videos, covers, and synopses are preserved."),
        ("Str.ResetButton", "恢复默认", "Reset"),
        ("Str.SettingsAppearanceSection", "外观", "APPEARANCE"),
        ("Str.Theme", "主题", "Theme"),
        ("Str.ThemeHint", "切换后立即应用，下次启动保留选择。", "Applies immediately and persists across restarts."),
        ("Str.ThemeDark", "深色", "Dark"),
        ("Str.ThemeLight", "浅色", "Light"),
        ("Str.Language", "界面语言 / Language", "Language / 界面语言"),
        ("Str.LanguageHint", "切换软件显示语言，立即生效并自动保存。", "Switch display language immediately and save automatically."),
        ("Str.SettingsAboutSection", "关于", "ABOUT"),
        ("Str.AboutHint", "随程序分发的开源组件及其许可证。", "Open-source components and licenses bundled with this app."),
        ("Str.ThirdPartyNotices", "第三方声明", "Third-Party Notices"),
        ("Str.ToolsAndDiagnostics", "工具与诊断", "Tools & Diagnostics"),
        ("Str.YtDlpPath", "yt-dlp 路径", "yt-dlp Path"),
        ("Str.FfmpegPath", "FFmpeg 路径（合并与转码需要）", "FFmpeg Path (required for merge & transcode)"),
        ("Str.CookieFile", "Cookie 文件（可导入已有会话）", "Cookie File (import an existing session)"),
        ("Str.Choose", "选择", "Browse"),
        ("Str.Import", "导入", "Import"),
        ("Str.TestTikTok", "测试 TikTok 会话", "Test TikTok Session"),
        ("Str.CheckEnv", "检查运行环境", "Check Environment"),

        // Drama detail window
        ("Str.DetailTitle", "短剧详情", "Drama Details"),
        ("Str.PreviewEp1", "▶  预览第 1 集", "▶  Preview Ep 1"),
        ("Str.Quality", "画质", "Quality"),
        ("Str.Codec", "编码", "Codec"),
        ("Str.CodecH264Tooltip", "仅在 540p 下选择 H.264；高分辨率可下载后在媒体库转换。", "H.264 is only available at 540p; higher resolutions can be converted in Library."),
        ("Str.Apply", "应用", "Apply"),
        ("Str.RangeTooltip", "例如 1-20,25,30-32", "e.g. 1-20,25,30-32"),
        ("Str.LoadingEpisodes", "正在读取剧集…", "Loading episodes…"),
        ("Str.AddToQueue", "加入下载队列", "Add to Queue"),

        // Library series window
        ("Str.LibrarySeriesTitle", "本地短剧", "Local Drama"),
        ("Str.PlayButton", "▶  播放", "▶  Play"),
        ("Str.BuiltInPreview", "内置预览", "Built-in Preview"),
        ("Str.BuiltInPreviewTooltip", "兼容性取决于 Windows 已安装的视频解码器", "Compatibility depends on video codecs installed on Windows"),
        ("Str.UpdateTooltip", "在线检查缺失和不完整的剧集，并补下载", "Check online for missing or incomplete episodes and download them"),
        ("Str.ConvertTooltip", "在 H264 子目录生成兼容副本，保留原始文件", "Create compatible H.264 copies in the H264 subfolder while keeping originals"),
        ("Str.SpeedQuality", "质量优先", "Best Quality"),
        ("Str.SpeedBalanced", "均衡", "Balanced"),
        ("Str.SpeedFast", "快速", "Fast"),
        ("Str.MergeH264", "合并 H.264", "Merge H.264"),
        ("Str.NoLocalEpisodes", "没有本地单集文件", "No local episode files"),

        // Login window
        ("Str.LoginTitle", "TikTok 登录", "TikTok Sign In"),
        ("Str.SaveCookie", "保存 Cookie", "Save Cookies"),
        ("Str.LoginHeader", "TikTok 账号登录", "Sign in to TikTok"),
        ("Str.LoginHint", "登录后 Cookie 仅保存在本机，用于 yt-dlp 访问需要登录的内容。", "Cookies are stored locally only so yt-dlp can access authenticated content."),
        ("Str.PreparingBrowser", "正在准备浏览器…", "Preparing browser…"),

        // Preview window
        ("Str.PreviewTitle", "视频预览", "Video Preview"),
        ("Str.OpeningVideo", "正在打开视频…", "Opening video…"),
        ("Str.Pause", "暂停", "Pause"),
        ("Str.Stop", "停止", "Stop")
    ];

    public static void Apply(string? language)
    {
        CurrentLanguage = Normalize(language);
        var application = Application.Current;
        if (application is not null)
        {
            if (!application.Dispatcher.CheckAccess())
                application.Dispatcher.Invoke(ApplyResources);
            else
                ApplyResources();
        }
        LanguageChanged?.Invoke(null, EventArgs.Empty);
    }

    private static void ApplyResources()
    {
        var resources = Application.Current?.Resources;
        if (resources is null) return;
        foreach (var (key, zh, en) in Strings)
            resources[key] = IsEnglish ? en : zh;
    }
}
