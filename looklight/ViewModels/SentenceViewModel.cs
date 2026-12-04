using looklight.Services.Interfaces;

namespace looklight.ViewModels;

/// <summary>
/// 句子标签页：输入自己写的英文句子，交给 <see cref="IDeepSeekClient.AnalyzeSentenceAsync"/>
/// 判断是否符合英语的表达逻辑和习惯，并拿到逐项分析、优化版本和学习建议。
/// 输入其实只是一个单词时，句子审阅用不上，交给宿主转去查词页。
/// </summary>
public sealed class SentenceViewModel : QueryViewModel
{
    /// <summary>一句话通常不长，这个上限已经足够装下带从句的复杂句，再长就不是「一句」了。</summary>
    private const int InputLengthLimit = 500;

    private readonly IDeepSeekClient _client;

    public SentenceViewModel(IConfigService configService, IDeepSeekClient client, IHistoryService history)
        : base(configService, history)
        => _client = client;

    /// <summary>
    /// 输入被认成单词时交给宿主的入口：参数是要查的词，返回 true 表示宿主已经接手
    /// （搬到查词页并执行查询）。宿主没挂这个入口时仍然按句子处理。
    /// </summary>
    public Func<string, bool>? WordInputHandler { get; set; }

    protected override string IdleButtonText => "分析";

    protected override string BusyButtonText => "分析中…";

    protected override string BusyStatusText => "正在分析句子…";

    protected override QueryScope Scope => QueryScope.Sentence;

    protected override int MaxInputLength => InputLengthLimit;

    protected override string EmptyInputMessage => "请输入要分析的句子";

    protected override Task<string> FetchAsync(string input, CancellationToken ct)
        => _client.AnalyzeSentenceAsync(input, ct);

    /// <summary>输入是单词而不是句子时，让宿主转去查词页，本页不再分析。</summary>
    protected override bool TryRedirect(string input)
        => IsSingleWord(input) && WordInputHandler?.Invoke(input) == true;

    /// <summary>
    /// 判断输入是「一个词」还是「句子」：不含空白、只由字母组成，
    /// 允许词内的连字符和撇号（don't、well-known）。
    /// 中文没有空格分词，含中日韩文字的输入一律按句子处理，走句子模板自己的参考译文分支。
    /// </summary>
    private static bool IsSingleWord(string input)
    {
        // 首尾必须是字母，中间的连字符和撇号才算词内符号
        if (input.Length == 0 || !IsWordLetter(input[0]) || !IsWordLetter(input[^1])) return false;

        for (var i = 1; i < input.Length - 1; i++)
        {
            if (IsWordLetter(input[i]) || input[i] is '\'' or '’' or '-') continue;
            return false;
        }

        return true;
    }

    /// <summary>能构成单词的字母；空白、数字、标点、中日韩文字都不算。</summary>
    private static bool IsWordLetter(char c) => char.IsLetter(c) && c is not (>= '\u3400' and <= '\u9fff');
}
