using System.Diagnostics;
using System.IO;
using Dapper;
using Microsoft.Data.Sqlite;
using looklight.Services.Interfaces;

namespace looklight.Services;

/// <summary>
/// 提问模板的 SQLite 存储，和查询历史共用 %APPDATA%\looklight\looklight.db。
/// 首次建表时把 config.json 的 AskPattern（有效的话）作为默认模板写进去，之后都在界面上管理。
/// </summary>
public sealed class AskPatternService : IAskPatternService
{
    private const string DefaultPatternName = "默认模板";

    private const string FallbackPattern = "请回答下面的问题，使用 Markdown 格式：\n{input}";

    private const string TableColumnsSql = "SELECT name FROM pragma_table_info('AskPatterns');";

    private const string CreateTableSql =
        """
        CREATE TABLE IF NOT EXISTS AskPatterns (
            Id         INTEGER PRIMARY KEY AUTOINCREMENT,
            Name       TEXT NOT NULL,
            Pattern    TEXT NOT NULL,
            UsageCount INTEGER NOT NULL DEFAULT 0
        );
        """;

    private const string SeedSql =
        "INSERT INTO AskPatterns (Name, Pattern, UsageCount) VALUES (@name, @pattern, 0);";

    private const string SelectAllSql =
        "SELECT Id, Name, Pattern, UsageCount FROM AskPatterns ORDER BY Id;";

    private const string InsertSql =
        "INSERT INTO AskPatterns (Name, Pattern, UsageCount) VALUES (@name, @pattern, 0) RETURNING Id;";

    private const string UpdateSql =
        "UPDATE AskPatterns SET Name = @name, Pattern = @pattern WHERE Id = @id;";

    private const string DeleteSql = "DELETE FROM AskPatterns WHERE Id = @id;";

    private const string IncrementSql =
        "UPDATE AskPatterns SET UsageCount = UsageCount + 1 WHERE Id = @id RETURNING UsageCount;";

    private readonly string _connectionString;
    private readonly Exception? _initError;

    public AskPatternService(IConfigService configService)
    {
        var databasePath = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
            "looklight",
            "looklight.db");

        _connectionString = new SqliteConnectionStringBuilder
        {
            DataSource = databasePath,
            Mode = SqliteOpenMode.ReadWriteCreate
        }.ToString();

        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(databasePath)!);
            using var connection = new SqliteConnection(_connectionString);
            if (EnsureSchema(connection))
                Seed(connection, configService.Config.AskPattern);
        }
        catch (Exception ex)
        {
            _initError = ex;
            Debug.WriteLine($"初始化提问模板数据库失败（{databasePath}）: {ex.Message}");
        }
    }

    public async Task<IReadOnlyList<AskPattern>> GetAllAsync(CancellationToken ct = default)
    {
        EnsureAvailable();

        await using var connection = new SqliteConnection(_connectionString);
        var rows = await connection.QueryAsync<Row>(
            new CommandDefinition(SelectAllSql, cancellationToken: ct));
        return rows.Select(row => new AskPattern(row.Id, row.Name, row.Pattern, row.UsageCount)).ToList();
    }

    public async Task<AskPattern> AddAsync(string name, string pattern, CancellationToken ct = default)
    {
        EnsureAvailable();

        await using var connection = new SqliteConnection(_connectionString);
        var id = await connection.ExecuteScalarAsync<int>(new CommandDefinition(InsertSql,
            new { name, pattern }, cancellationToken: ct));
        return new AskPattern(id, name, pattern, 0);
    }

    public async Task UpdateAsync(int id, string name, string pattern, CancellationToken ct = default)
    {
        EnsureAvailable();

        await using var connection = new SqliteConnection(_connectionString);
        await connection.ExecuteAsync(new CommandDefinition(UpdateSql,
            new { id, name, pattern }, cancellationToken: ct));
    }

    public async Task DeleteAsync(int id, CancellationToken ct = default)
    {
        EnsureAvailable();

        await using var connection = new SqliteConnection(_connectionString);
        await connection.ExecuteAsync(new CommandDefinition(DeleteSql, new { id }, cancellationToken: ct));
    }

    public async Task<int> IncrementUsageAsync(int id, CancellationToken ct = default)
    {
        EnsureAvailable();

        await using var connection = new SqliteConnection(_connectionString);
        var count = await connection.ExecuteScalarAsync<int?>(new CommandDefinition(IncrementSql,
            new { id }, cancellationToken: ct));
        return count ?? 0;
    }

    private void EnsureAvailable()
    {
        if (_initError is not null)
            throw new InvalidOperationException($"提问模板数据库不可用：{_initError.Message}", _initError);
    }

    /// <summary>建表；返回 true 表示这次新建了表（需要写入默认模板）。</summary>
    private static bool EnsureSchema(SqliteConnection connection)
    {
        var columns = connection.Query<string>(TableColumnsSql).ToHashSet();
        if (columns.Count > 0) return false;

        connection.Execute(CreateTableSql);
        return true;
    }

    private static void Seed(SqliteConnection connection, string configuredPattern)
    {
        var pattern = !string.IsNullOrWhiteSpace(configuredPattern)
                      && configuredPattern.Contains(DeepSeekClient.AskPlaceholder, StringComparison.Ordinal)
            ? configuredPattern
            : FallbackPattern;

        connection.Execute(SeedSql, new { name = DefaultPatternName, pattern });
    }

    private sealed class Row
    {
        public int Id { get; init; }
        public string Name { get; init; } = "";
        public string Pattern { get; init; } = "";
        public int UsageCount { get; init; }
    }
}
