using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Text.RegularExpressions;
using Dapper;
using Microsoft.Data.Sqlite;
using looklight.Services.Interfaces;

namespace looklight.Services;

/// <summary>
/// 查询历史的本地缓存：数据库放在 %APPDATA%\looklight\looklight.db，
/// 和 settings.json 同级，既不进仓库，也不会被重新构建覆盖。
/// 数据库不可用（目录只读、文件损坏等）时退化成「没有历史」，查询照常走网络。
/// </summary>
public sealed class HistoryService : IHistoryService
{
    // 同一输入在同一模型、同一标签页下的结果唯一；换模型等于换一套答案，
    // 而查词和审句对同一句话给的答案完全不同，所以模型和标签页都算在唯一键里
    private const string CreateTableSql =
        """
        CREATE TABLE IF NOT EXISTS QueryHistory (
            Id       INTEGER PRIMARY KEY AUTOINCREMENT,
            QueryKey TEXT NOT NULL,
            Input    TEXT NOT NULL,
            Model    TEXT NOT NULL,
            Scope    TEXT NOT NULL,
            Result   TEXT NOT NULL,
            SavedAt  TEXT NOT NULL,
            UNIQUE (QueryKey, Model, Scope)
        );
        """;

    // 老版本的库没有 Scope 列，唯一键只有「输入 + 模型」。表级约束改不了，按 SQLite 官方推荐的做法重建表：
    // 老记录全是查词结果，搬进新表时统一标成 word
    private const string RenameOldTableSql = "ALTER TABLE QueryHistory RENAME TO QueryHistory_Old;";

    private const string CopyOldRowsSql =
        """
        INSERT INTO QueryHistory (QueryKey, Input, Model, Scope, Result, SavedAt)
        SELECT QueryKey, Input, Model, 'word', Result, SavedAt FROM QueryHistory_Old;
        """;

    private const string DropOldTableSql = "DROP TABLE QueryHistory_Old;";

    private const string TableColumnsSql = "SELECT name FROM pragma_table_info('QueryHistory');";

    private const string FindSql =
        """
        SELECT Result, SavedAt FROM QueryHistory
        WHERE QueryKey = @key AND Model = @model AND Scope = @scope
        LIMIT 1;
        """;

    // 输入片段匹配归一化后的 QueryKey；instr 直接做子串查找，不需要处理 LIKE 通配符转义
    private const string SearchSql =
        """
        SELECT Input, SavedAt FROM QueryHistory
        WHERE Model = @model AND Scope = @scope AND instr(QueryKey, @key) > 0
        ORDER BY SavedAt DESC
        LIMIT @limit;
        """;

    // 同一输入重查时覆盖旧结果，时间也跟着更新，表里不会为同一个词堆历史版本
    private const string UpsertSql =
        """
        INSERT INTO QueryHistory (QueryKey, Input, Model, Scope, Result, SavedAt)
        VALUES (@key, @input, @model, @scope, @result, @savedAt)
        ON CONFLICT (QueryKey, Model, Scope) DO UPDATE SET
            Input   = excluded.Input,
            Result  = excluded.Result,
            SavedAt = excluded.SavedAt;
        """;

    private static readonly Regex WhitespaceRegex = new(@"\s+", RegexOptions.Compiled);

    private readonly string _connectionString;

    // 初始化失败后别再反复试它，直接当没有历史用
    private bool _available;

    public string DatabasePath { get; }

    public HistoryService()
    {
        DatabasePath = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
            "looklight",
            "looklight.db");

        _connectionString = new SqliteConnectionStringBuilder
        {
            DataSource = DatabasePath,
            Mode = SqliteOpenMode.ReadWriteCreate
        }.ToString();

        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(DatabasePath)!);
            using var connection = new SqliteConnection(_connectionString);
            EnsureSchema(connection);
            _available = true;
        }
        catch (Exception ex)
        {
            Debug.WriteLine($"初始化查询历史数据库失败（{DatabasePath}）: {ex.Message}");
        }
    }

    public async Task<HistoryHit?> FindAsync(string input, string model, QueryScope scope,
        string? discriminator = null, CancellationToken ct = default)
    {
        if (!_available) return null;

        try
        {
            await using var connection = new SqliteConnection(_connectionString);
            var row = await connection.QuerySingleOrDefaultAsync<Row>(
                new CommandDefinition(FindSql,
                    new { key = NormalizeKey(input), model, scope = ScopeKey(scope, discriminator) },
                    cancellationToken: ct));

            if (row is null) return null;

            return new HistoryHit(row.Result, ParseSavedAt(row.SavedAt));
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception ex)
        {
            // 读失败只意味着这次没命中，不影响上网查
            Debug.WriteLine($"读取查询历史失败: {ex.Message}");
            return null;
        }
    }

    public async Task SaveAsync(string input, string model, QueryScope scope, string result,
        string? discriminator = null, CancellationToken ct = default)
    {
        if (!_available || string.IsNullOrWhiteSpace(result)) return;

        try
        {
            await using var connection = new SqliteConnection(_connectionString);
            await connection.ExecuteAsync(new CommandDefinition(UpsertSql, new
            {
                key = NormalizeKey(input),
                input = input.Trim(),
                model,
                scope = ScopeKey(scope, discriminator),
                result,
                savedAt = DateTimeOffset.UtcNow.ToString("O", CultureInfo.InvariantCulture)
            }, cancellationToken: ct));
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception ex)
        {
            // 结果已经在界面上了，存不进历史不该变成查询失败
            Debug.WriteLine($"保存查询历史失败: {ex.Message}");
        }
    }

    public async Task<IReadOnlyList<HistoryEntry>> SearchAsync(string input, string model, QueryScope scope,
        int limit = 10, CancellationToken ct = default)
    {
        if (!_available || limit <= 0) return Array.Empty<HistoryEntry>();

        var key = NormalizeKey(input);
        if (key.Length == 0) return Array.Empty<HistoryEntry>();

        try
        {
            await using var connection = new SqliteConnection(_connectionString);
            var rows = await connection.QueryAsync<SearchRow>(new CommandDefinition(SearchSql,
                new { key, model, scope = ScopeKey(scope), limit }, cancellationToken: ct));
            return rows
                .Select(row => new HistoryEntry(row.Input, ParseSavedAt(row.SavedAt)))
                .ToList();
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception ex)
        {
            // 和读取单条历史一样，搜索失败只当作没有匹配
            Debug.WriteLine($"搜索查询历史失败: {ex.Message}");
            return Array.Empty<HistoryEntry>();
        }
    }

    private static DateTimeOffset ParseSavedAt(string value)
        => DateTimeOffset.TryParse(value, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out var parsed)
            ? parsed
            : DateTimeOffset.MinValue;

    /// <summary>建表；已有的老库按当前结构重建一次，把原有记录迁过来。</summary>
    private static void EnsureSchema(SqliteConnection connection)
    {
        var columns = connection.Query<string>(TableColumnsSql).ToHashSet();
        if (columns.Count == 0 || columns.Contains("Scope"))
        {
            connection.Execute(CreateTableSql);
            return;
        }

        // 重建放在一个事务里：中途失败就整个回滚，老表原样留着，下次启动再试
        connection.Open();
        using var transaction = connection.BeginTransaction();
        connection.Execute(RenameOldTableSql, transaction: transaction);
        connection.Execute(CreateTableSql, transaction: transaction);
        connection.Execute(CopyOldRowsSql, transaction: transaction);
        connection.Execute(DropOldTableSql, transaction: transaction);
        transaction.Commit();
    }

    /// <summary>数据库里存的标签页标识；带区分标识时写成「标签页:区分标识」。</summary>
    private static string ScopeKey(QueryScope scope, string? discriminator = null)
    {
        var key = scope switch
        {
            QueryScope.Sentence => "sentence",
            QueryScope.Ask => "ask",
            _ => "word"
        };
        return string.IsNullOrEmpty(discriminator) ? key : $"{key}:{discriminator}";
    }

    /// <summary>
    /// 命中用的键：去掉首尾空白、把连续空白折成一个空格、转小写，
    /// 这样「Hello」「 hello 」「HELLO   WORLD」这类写法差异能共用同一条记录。
    /// </summary>
    private static string NormalizeKey(string input)
        => WhitespaceRegex.Replace(input.Trim(), " ").ToLowerInvariant();

    private sealed class Row
    {
        public string Result { get; init; } = "";
        public string SavedAt { get; init; } = "";
    }

    private sealed class SearchRow
    {
        public string Input { get; init; } = "";
        public string SavedAt { get; init; } = "";
    }
}
