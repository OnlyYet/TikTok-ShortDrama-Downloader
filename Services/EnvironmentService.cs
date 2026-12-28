namespace ShortDramaCN.Services;

public sealed record EnvironmentCheck(bool YtDlpReady, bool FfmpegReady, bool CookieReady, string Report);

public static class EnvironmentService
{
    public static string? FindBundledTool(string fileName)
    {
        var candidates = new[]
        {
            Path.Combine(AppContext.BaseDirectory, "tools", fileName),
            Path.Combine(AppContext.BaseDirectory, fileName),
            Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", "tools", fileName))
        };
        return candidates.FirstOrDefault(File.Exists);
    }

    public static EnvironmentCheck Check(AppSettings settings)
    {
        var yt = !string.IsNullOrWhiteSpace(settings.YtDlpPath) && File.Exists(settings.YtDlpPath);
        var ff = !string.IsNullOrWhiteSpace(settings.FfmpegPath) && (File.Exists(settings.FfmpegPath) || File.Exists(Path.Combine(settings.FfmpegPath, "ffmpeg.exe")));
        var cookie = TikTokLoginService.HasValidSession(settings.CookieFile);
        var lines = new[]
        {
            $"yt-dlp：{(yt ? "已就绪" : "未配置")}",
            $"FFmpeg：{(ff ? "已就绪" : "未配置（下载合并/转码时需要）")}",
            $"TikTok Cookie：{(cookie ? "已保存本地有效会话（在线状态待测试）" : "未保存有效登录会话")}",
            $"下载目录：{settings.DownloadFolder}"
        };
        return new EnvironmentCheck(yt, ff, cookie, string.Join("\n", lines));
    }
}
