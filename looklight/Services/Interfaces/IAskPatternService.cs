namespace looklight.Services.Interfaces;

/// <summary>一条保存在数据库里的提问模板（ask 页使用）。</summary>
/// <param name="Id">自增主键。</param>
/// <param name="Name">下拉框里显示的名字。</param>
/// <param name="Pattern">模板内容，其中包含 {input} 占位符。</param>
/// <param name="UsageCount">累计使用次数，每次用该模板发起查询加一。</param>
public sealed record AskPattern(int Id, string Name, string Pattern, int UsageCount);

/// <summary>
/// 提问模板的本地存储（SQLite，和查询历史同一个库）。
/// 支持读取全部模板、新增、修改、删除以及累计使用次数。
/// </summary>
public interface IAskPatternService
{
    /// <summary>按创建顺序（Id 升序）返回所有模板；数据库不可用时抛异常。</summary>
    Task<IReadOnlyList<AskPattern>> GetAllAsync(CancellationToken ct = default);

    /// <summary>新增一条模板，使用次数从 0 开始，返回新建的记录。</summary>
    Task<AskPattern> AddAsync(string name, string pattern, CancellationToken ct = default);

    /// <summary>修改模板名称和内容（使用次数保持不变）。</summary>
    Task UpdateAsync(int id, string name, string pattern, CancellationToken ct = default);

    /// <summary>删除模板。</summary>
    Task DeleteAsync(int id, CancellationToken ct = default);

    /// <summary>使用次数加一，返回加完后的次数；模板不存在时返回 0。</summary>
    Task<int> IncrementUsageAsync(int id, CancellationToken ct = default);
}
