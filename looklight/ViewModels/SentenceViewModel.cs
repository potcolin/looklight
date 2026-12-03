using looklight.Services.Interfaces;

namespace looklight.ViewModels;

/// <summary>
/// 句子标签页：输入自己写的英文句子，交给 <see cref="IDeepSeekClient.AnalyzeSentenceAsync"/>
/// 判断是否符合英语的表达逻辑和习惯，并拿到逐项分析、优化版本和学习建议。
/// </summary>
public sealed class SentenceViewModel : QueryViewModel
{
    /// <summary>一句话通常不长，这个上限已经足够装下带从句的复杂句，再长就不是「一句」了。</summary>
    private const int InputLengthLimit = 500;

    private readonly IDeepSeekClient _client;

    public SentenceViewModel(IConfigService configService, IDeepSeekClient client, IHistoryService history)
        : base(configService, history)
        => _client = client;

    protected override string IdleButtonText => "分析";

    protected override string BusyButtonText => "分析中…";

    protected override string BusyStatusText => "正在分析句子…";

    protected override QueryScope Scope => QueryScope.Sentence;

    protected override int MaxInputLength => InputLengthLimit;

    protected override string EmptyInputMessage => "请输入要分析的句子";

    protected override Task<string> FetchAsync(string input, CancellationToken ct)
        => _client.AnalyzeSentenceAsync(input, ct);
}
