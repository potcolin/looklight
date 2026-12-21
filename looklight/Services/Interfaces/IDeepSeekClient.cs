namespace looklight.Services.Interfaces;

public interface IDeepSeekClient
{
    /// <param name="input">用户查询内容。</param>
    /// <param name="chineseOnly">输入是否为纯中文，是则要求先给出简单英文释义。</param>
    Task<string> QueryAsync(string input, bool chineseOnly = false, CancellationToken ct = default);

    /// <summary>
    /// 按用户配置的提问模板调用模型：把模板里的 <c>{input}</c> 占位符替换成输入内容后整体发送。
    /// 模板为空或缺少占位符时抛 <see cref="InvalidOperationException"/>。
    /// </summary>
    Task<string> AskAsync(string pattern, string input, CancellationToken ct = default);
}
