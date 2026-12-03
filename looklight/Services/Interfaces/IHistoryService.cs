namespace looklight.Services.Interfaces;

/// <summary>结果来自哪个标签页：同一个输入在两个标签页下的答案不同，历史要分开存。</summary>
public enum QueryScope
{
    /// <summary>查单词 / 短语。</summary>
    Word,

    /// <summary>审阅句子。</summary>
    Sentence
}

/// <summary>查到的一条历史记录。</summary>
/// <param name="Result">当时保存的 Markdown 结果。</param>
/// <param name="SavedAt">保存时间（UTC）；解析不出来时是 <see cref="DateTimeOffset.MinValue"/>。</param>
public readonly record struct HistoryHit(string Result, DateTimeOffset SavedAt);

/// <summary>
/// 查询结果的本地历史（SQLite）。同一输入在同一模型、同一标签页下再查时直接复用上次结果，
/// 不再走网络、也不再消耗 token。
/// </summary>
public interface IHistoryService
{
    /// <summary>按输入找历史结果；没有命中或数据库不可用时返回 null。</summary>
    Task<HistoryHit?> FindAsync(string input, string model, QueryScope scope, CancellationToken ct = default);

    /// <summary>保存（或覆盖）一条查询结果。写失败不影响本次查询。</summary>
    Task SaveAsync(string input, string model, QueryScope scope, string result, CancellationToken ct = default);
}
