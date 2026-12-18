using System.Net.Http;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using looklight.Services.Interfaces;

namespace looklight.Services;

/// <summary>
/// 调用 DeepSeek chat completions 接口，使用固定询问模板。
/// </summary>
public sealed class DeepSeekClient : IDeepSeekClient
{
    /// <summary>固定询问模板。</summary>
    public const string PromptTemplate =
        "你是一个简洁的词典助手。用户会输入英文单词、词语或中英文句子。" +
        "如果输入是单词或短语，请按以下顺序回答：" +
        "一、音标与词性；" +
        "二、释义：按词性分组，并按不同含义逐条列出中文释义，" +
        "每条释义后面紧跟一条能体现该特定含义的英文例句及其中文翻译；" +
        "不同含义必须各配各自的例句，不要让多个义项共用一条例句，也不要出现例句与含义对不上的情况；" +
        "如果有多个词性，每个词性下的各个义项同样各配例句；" +
        "三、变形小节：用 Markdown 列表逐条列出对应的词形变化，只列该词性实际存在的项：" +
        "动词：第三人称单数、过去式、过去分词、现在分词（不规则变化在括号内注明 irregular）；" +
        "名词：复数（不可数则注明「无复数」）、所有格；" +
        "形容词与副词：比较级、最高级（无比较级则注明）；" +
        "代词与限定词：主格、宾格、形容词性物主代词、名词性物主代词、反身代词等适用项；" +
        "同一单词有多种词性时，按词性分组分别给出变形；" +
        "短语按中心词给出整条短语的变形，如动词短语给出各时态与第三人称单数形式。" +
        "如果输入是句子而不是单词或短语，请给出整句翻译和简要语法说明，不必给释义、例句和变形。" +
        "回答请使用 Markdown 格式，简洁直接，不要多余的开场白和客套话。";

    /// <summary>输入为纯中文时追加的要求：先给一行简单英文释义。</summary>
    public const string ChineseInputNote =
        "当用户输入是纯中文词语时，请在整个回答的最开头先用一行给出简单的英文释义，" +
        "格式为：**英文释义**：<对应的英文单词或短语>（<词性>）— <一句简短英文解释>，" +
        "然后再按上述格式继续回答。";

    /// <summary>句子审阅用的固定模板：判断是否符合英语表达习惯，再给改写和学习建议。</summary>
    public const string SentencePromptTemplate =
        """
        你是一位英语写作教练。用户会输入自己写的英文句子，你的任务是把它读透：
        判断它是否符合英语的表达逻辑和习惯，指出问题，给出更好的写法，并给学习建议。

        回答固定分四个小节，小标题文字和顺序都不要改：

        ## 一、总评
        先用一句话给结论，例如「地道」「语法正确但不够自然」「有明显语法错误」；
        再给一个 0-100 的分数；然后用一句话点出问题集中在哪几方面
        （时态、语态、主谓一致、冠词与单复数、介词与固定搭配、词序、用词、语气等）。
        没有明显问题时，说明它好在哪。

        ## 二、逐项分析
        依次检查：句子主干与成分、时态与语态、主谓一致、冠词与单复数、介词与固定搭配、
        词序、用词是否精准、语气是否得体。
        只写这个句子实际涉及的点，每条按「原句片段 → 问题及原因（为什么不符合英语习惯）→ 建议」来写，
        被引用的原句片段用行内代码标出。没有问题的方面不要硬挑错，用一句话说明为什么地道即可。
        输入不止一句时，按句分别分析。

        ## 三、优化版本
        给两个改写，从「最小改动」到「更地道」。
        每个版本先用 Markdown 引用块给出完整的英文句子，再用一两句中文说明改了什么、为什么更好、适合什么场合。
        原句已经很到位时，给出一个措辞更精炼或更高级的替代，并说明两者的差别。

        ## 四、学习建议
        针对这个句子暴露出来的弱点，给两三条马上能用上的建议：需要补的语法点、
        值得记住的固定搭配或句型、可以替换的近义表达；每条配一个简短的英文示例。

        其他要求：
        - 用户输入里完全没有英文时，先在上述四小节之前加一个「参考译文」小节，给两个自然的英文译法，
          再以第一个译法为对象继续分析。
        - 全程用中文讲解，引用的英文保持英文原文。
        - 只谈这个句子，不要写与它无关的通用学习方法。
        - 不要重复整段原句，不要多余的开场白和客套话。
        """;

    /// <summary>AskPattern 里代表用户输入内容的占位符。</summary>
    public const string AskPlaceholder = "{input}";

    private static readonly HttpClient Http = new() { Timeout = TimeSpan.FromSeconds(60) };

    private readonly IConfigService _configService;

    public DeepSeekClient(IConfigService configService) => _configService = configService;

    public async Task<string> QueryAsync(string input, bool chineseOnly = false, CancellationToken ct = default)
    {
        var systemPrompt = chineseOnly
            ? PromptTemplate + "\n\n" + ChineseInputNote
            : PromptTemplate;

        return await CompleteAsync(systemPrompt, input, ct);
    }

    public async Task<string> AnalyzeSentenceAsync(string sentence, CancellationToken ct = default)
        => await CompleteAsync(SentencePromptTemplate, sentence, ct);

    public async Task<string> AskAsync(string pattern, string input, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(pattern))
            throw new InvalidOperationException(
                $"尚未配置 AskPattern，请在 config.json 中填写（用 {AskPlaceholder} 表示输入内容）。");
        if (!pattern.Contains(AskPlaceholder, StringComparison.Ordinal))
            throw new InvalidOperationException(
                $"config.json 的 AskPattern 缺少占位符 {AskPlaceholder}。");

        // 模板本身就是完整的提问，替换占位符后直接作为用户消息发送，不再附加系统提示
        return await CompleteAsync(null, pattern.Replace(AskPlaceholder, input, StringComparison.Ordinal), ct);
    }

    /// <summary>各功能只在系统提示上不同，请求、鉴权和取内容的逻辑都走这里；systemPrompt 为空时只发用户消息。</summary>
    private async Task<string> CompleteAsync(string? systemPrompt, string userContent, CancellationToken ct)
    {
        var config = _configService.Config;
        if (string.IsNullOrWhiteSpace(config.ApiKey))
            throw new InvalidOperationException("尚未配置 API Key，请点击主窗口的「设置 API Key」填写。");

        var messages = new List<object>(2);
        if (!string.IsNullOrWhiteSpace(systemPrompt))
            messages.Add(new { role = "system", content = systemPrompt });
        messages.Add(new { role = "user", content = userContent });

        var payload = new
        {
            model = config.Model,
            messages,
            temperature = 0.3,
            // 词典查询和句子审阅都用不上推理：关掉默认开启的思考模式，省下思维链那部分输出 token，也快得多
            thinking = new { type = "disabled" }
        };

        using var request = new HttpRequestMessage(HttpMethod.Post, config.Endpoint)
        {
            Content = new StringContent(JsonSerializer.Serialize(payload), Encoding.UTF8, "application/json")
        };
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", config.ApiKey);

        using var resp = await Http.SendAsync(request, ct);
        var body = await resp.Content.ReadAsStringAsync(ct);
        if (!resp.IsSuccessStatusCode)
            throw new HttpRequestException($"DeepSeek 请求失败（HTTP {(int)resp.StatusCode}）：{body}");

        using var doc = JsonDocument.Parse(body);
        return doc.RootElement
            .GetProperty("choices")[0]
            .GetProperty("message")
            .GetProperty("content")
            .GetString() ?? "";
    }
}
