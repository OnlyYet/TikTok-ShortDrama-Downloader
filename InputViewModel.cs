using System.Collections.ObjectModel;
using ShortDramaCN.Services;

namespace ShortDramaCN;

public sealed partial class MainViewModel
{
    private bool _inputBusy, _inputQueueBusy, _inputFromPaste;
    private string _inputStatus = "", _inputBatchSummary = "";
    private readonly Dictionary<string, DramaDetail> _inputDetails = [];
    private sealed record InputExpansionOutcome(IReadOnlyList<DramaCard> Cards, bool IsProfile = false, DramaDetail? Detail = null, string? Error = null, bool Unsupported = false);
    public ObservableCollection<DramaCard> InputResults { get; } = [];
    public bool InputBusy => _inputBusy;
    public bool InputQueueBusy => _inputQueueBusy;
    public bool InputCanSubmit => !InputBusy && !InputQueueBusy && !SessionChanging;
    public bool InputHasResults => InputResults.Count > 0;
    public bool InputCanClear => InputHasResults && InputCanSubmit;
    public bool InputFromPaste => _inputFromPaste;
    public bool InputShowBatchBar => InputFromPaste && InputHasResults;
    public bool InputCanDownloadAll => InputShowBatchBar && InputCanSubmit;
    public string InputStatus => _inputStatus;
    public string InputBatchSummary => _inputBatchSummary;
    public string InputEmptyMessage => InputBusy
        ? LocalizationService.T("正在查找短剧，请稍候…", "Searching dramas, please wait…")
        : LocalizationService.T(
            "搜索短剧名称，或粘贴 TikTok 短剧、视频或用户主页链接。\n点击海报选择集数和预览；点击右上角下载按钮可下载整剧。\n多个链接可分行粘贴，按 Enter 开始，Shift+Enter 换行。",
            "Search by drama title, or paste TikTok drama, video, or profile links.\nClick a poster to pick episodes and preview; click the top-right download button for the full series.\nPaste multiple links on separate lines. Press Enter to start, Shift+Enter for a new line.");

    public void ShowInputMessage(string message)
    {
        _inputStatus = message; OnChanged(nameof(InputStatus)); Status = message;
    }

    private static string InputFailureSummary(IReadOnlyList<string> failures) => string.Join("；", failures.Take(3).Select(x => x.Length > 240 ? x[..240] + "…" : x)) +
        (failures.Count > 3 ? $"；另有 {failures.Count - 3} 项" : "");

    private void NotifyInputState()
    {
        foreach (var property in new[] { nameof(InputBusy), nameof(InputQueueBusy), nameof(InputCanSubmit), nameof(InputHasResults), nameof(InputCanClear), nameof(InputFromPaste), nameof(InputShowBatchBar), nameof(InputCanDownloadAll), nameof(InputBatchSummary), nameof(InputEmptyMessage) }) OnChanged(property);
    }

    public void ClearInputResults()
    {
        if (!InputCanSubmit) return;
        InputResults.Clear(); _inputDetails.Clear(); _inputFromPaste = false; _inputBatchSummary = "";
        ShowInputMessage(""); NotifyInputState();
    }

    public async Task<DramaDetail?> ParseDownloadInputAsync()
    {
        if (!InputCanSubmit) return null;
        var text = Input.Trim();
        if (text.Length == 0) { ShowInputMessage("请输入短剧名称、详情链接或短剧 ID。"); return null; }
        _inputBusy = true; NotifyInputState();
        try
        {
            var tokens = DownloadInputTokens.Extract(text);
            if (tokens.Count == 0)
            {
                _inputFromPaste = false; InputResults.Clear(); _inputDetails.Clear(); NotifyInputState();
                ShowInputMessage("正在按标题搜索…");
                foreach (var card in (await _provider.SearchAsync(text)).DistinctBy(x => x.Id)) InputResults.Add(card);
                ShowInputMessage(InputResults.Count == 0 ? "没有找到短剧，请换个名称重试。" : $"找到 {InputResults.Count} 部短剧，点击海报查看详情。");
                return null;
            }
            ShowInputMessage($"正在解析 {tokens.Count} 项输入…");
            using var limiter = new SemaphoreSlim(4, 4);
            var completed = 0;
            var outcomes = await Task.WhenAll(tokens.Select(async (token, index) =>
            {
                if (DownloadInputTokens.LooksLikeUrl(token) && !DownloadInputTokens.IsTrustedUrl(token)) return new InputExpansionOutcome([], Unsupported: true);
                await limiter.WaitAsync();
                try
                {
                    if (_provider is IDramaLinkProvider links)
                    {
                        var result = await links.ExpandLinkAsync(token);
                        return new InputExpansionOutcome(result.Dramas, result.IsProfile, Detail: result.Detail, Error: result.Dramas.Count == 0 ? $"第 {index + 1} 项没有找到短剧" : null);
                    }
                    var detail = await GetDetailAsync(token);
                    return new InputExpansionOutcome([detail.Drama], Detail: detail);
                }
                catch (Exception ex) { return new InputExpansionOutcome([], Error: $"第 {index + 1} 项：{ex.Message}"); }
                finally
                {
                    limiter.Release();
                    ShowInputMessage($"已处理 {++completed} / {tokens.Count} 项…");
                }
            }));
            var cards = outcomes.SelectMany(x => x.Cards).DistinctBy(x => x.Id).ToArray();
            var details = outcomes.Where(x => x.Detail is not null).Select(x => x.Detail!).DistinctBy(x => x.Drama.Id).ToDictionary(x => x.Drama.Id);
            var failures = outcomes.Where(x => x.Error is not null).Select(x => x.Error!).ToList();
            var unsupported = outcomes.Count(x => x.Unsupported); var anyProfile = outcomes.Any(x => x.IsProfile);
            var note = (unsupported > 0 ? $" 已跳过 {unsupported} 个非 TikTok / PineDrama 链接。" : "") +
                       (failures.Count > 0 ? $" {failures.Count} 项失败：{InputFailureSummary(failures)}" : "");
            if (cards.Length == 0)
            {
                ShowInputMessage("未能从输入中找到短剧，请检查链接或 ID。" + note); return null;
            }
            if (cards.Length == 1 && !anyProfile)
            {
                // Single-drama links leave the existing result shelf intact when the modal opens.
                var detail = details.GetValueOrDefault(cards[0].Id) ?? await GetDetailAsync(cards[0].Id);
                ShowInputMessage($"已解析《{detail.Drama.Name}》，请在详情中选择集数。" + note);
                return detail;
            }
            InputResults.Clear(); _inputDetails.Clear();
            foreach (var card in cards) InputResults.Add(card);
            foreach (var entry in details) _inputDetails[entry.Key] = entry.Value;
            _inputFromPaste = true;
            _inputBatchSummary = $"{cards.Length} 部短剧待下载" + (failures.Count > 0 ? $" · {failures.Count} 项失败" : "");
            ShowInputMessage($"已解析 {cards.Length} 部，请审阅下方结果后下载。" + note);
            return null;
        }
        catch (Exception ex) { ShowInputMessage("搜索 / 解析失败：" + ex.Message); return null; }
        finally { _inputBusy = false; NotifyInputState(); }
    }

    public async Task QueueInputDramasAsync(IEnumerable<DramaCard> source, bool showQueueAfter = false)
    {
        if (!InputCanSubmit) return;
        var cards = source.DistinctBy(x => x.Id).ToArray();
        if (cards.Length == 0) { ShowInputMessage("请先搜索或解析，再选择短剧下载。"); return; }
        var environment = EnvironmentService.Check(Settings);
        if (!environment.CookieReady || !environment.YtDlpReady)
        {
            ShowInputMessage(!environment.CookieReady ? "请先到设置中登录 TikTok 并保存 Cookie。" : "请先在设置中配置下载工具。"); return;
        }
        _inputQueueBusy = true; NotifyInputState();
        try
        {
            var added = 0; var series = 0; var failures = new List<string>();
            foreach (var card in cards)
            {
                try
                {
                    ShowInputMessage($"正在准备《{card.Name}》…");
                    var detail = _inputDetails.GetValueOrDefault(card.Id) ?? await GetDetailAsync(card.Id);
                    var drama = detail.Drama with
                    {
                        CoverUrl = detail.Drama.CoverUrl ?? card.CoverUrl ?? card.ThumbUrl,
                        Description = string.IsNullOrWhiteSpace(detail.Drama.Description) ? card.Description : detail.Drama.Description
                    };
                    if (detail.Episodes.Count == 0) throw new InvalidDataException("没有可下载的剧集。");
                    var count = await QueueEpisodesAsync(drama, detail.Episodes, "best", Codec, "");
                    added += count; if (count > 0) series++;
                }
                catch (Exception ex) { failures.Add($"{card.Name}：{ex.Message}"); }
            }
            var suffix = failures.Count > 0 ? $" {failures.Count} 部未能加入：{InputFailureSummary(failures)}" : "";
            _inputBatchSummary = added > 0 ? $"{series} 部短剧已加入队列" : failures.Count > 0 ? "未加入任务，请查看提示后重试" : "剧集已全部在队列中";
            ShowInputMessage((added > 0 ? $"已从 {series} 部短剧加入 {added} 集，可到下载队列查看。" : failures.Count > 0 ? "没有加入新任务。" : "所有剧集已在队列中，无需重复添加。") + suffix);
            if (showQueueAfter && added > 0) SelectedPage = "队列";
        }
        finally { _inputQueueBusy = false; NotifyInputState(); }
    }
}
