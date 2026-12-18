namespace looklight.Services.Interfaces;

/// <summary>结果来自哪个标签页：同一个输入在不同标签页下的答案不同，历史要分开存。</summary>
public enum QueryScope
{
    /// <summary>查单词 / 短语。</summary>
    Word,

    /// <summary>审阅句子。</summary>
    Sentence,

    /// <summary>按 AskPattern 提问。</summary>
    Ask
}

/// <summary>查到的一条历史记录。</summary>
/// <param name="Result">当时保存的 Markdown 结果。</param>
/// <param name="SavedAt">保存时间（UTC）；解析不出来时是 <see cref="DateTimeOffset.MinValue"/>。</param>
public readonly record struct HistoryHit(string Result, DateTimeOffset SavedAt);

/// <summary>历史搜索命中的一条记录：之前查过的输入及其保存时间。</summary>
/// <param name="Input">当时保存的原始输入。</param>
/// <param name="SavedAt">保存时间（UTC）；解析不出来时是 <see cref="DateTimeOffset.MinValue"/>。</param>
public readonly record struct HistoryEntry(string Input, DateTimeOffset SavedAt);

/// <summary>
/// 查询结果的本地历史（SQLite）。同一输入在同一模型、同一标签页下再查时直接复用上次结果，
/// 不再走网络、也不再消耗 token。
/// </summary>
public interface IHistoryService
{
    /// <summary>
    /// 按输入找历史结果；没有命中或数据库不可用时返回 null。
    /// discriminator 用于在同一标签页内再区分归属（ask 页按所选模板区分），null 表示不区分。
    /// </summary>
    Task<HistoryHit?> FindAsync(string input, string model, QueryScope scope, string? discriminator = null,
        CancellationToken ct = default);

    /// <summary>保存（或覆盖）一条查询结果。写失败不影响本次查询。</summary>
    Task SaveAsync(string input, string model, QueryScope scope, string result, string? discriminator = null,
        CancellationToken ct = default);

    /// <summary>
    /// 按输入片段搜索同一模型、同一标签页下的历史记录（忽略大小写与多余空白，包含匹配即可），
    /// 最近保存的排在前面。没有匹配或数据库不可用时返回空列表。
    /// </summary>
    Task<IReadOnlyList<HistoryEntry>> SearchAsync(string input, string model, QueryScope scope, int limit = 10,
        CancellationToken ct = default);
}
