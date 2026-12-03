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
    // 同一输入在同一模型下的结果唯一；换模型等于换一套答案，所以模型也算在唯一键里
    private const string CreateTableSql =
        """
        CREATE TABLE IF NOT EXISTS QueryHistory (
            Id       INTEGER PRIMARY KEY AUTOINCREMENT,
            QueryKey TEXT NOT NULL,
            Input    TEXT NOT NULL,
            Model    TEXT NOT NULL,
            Result   TEXT NOT NULL,
            SavedAt  TEXT NOT NULL,
            UNIQUE (QueryKey, Model)
        );
        """;

    private const string FindSql =
        "SELECT Result, SavedAt FROM QueryHistory WHERE QueryKey = @key AND Model = @model LIMIT 1;";

    // 同一输入重查时覆盖旧结果，时间也跟着更新，表里不会为同一个词堆历史版本
    private const string UpsertSql =
        """
        INSERT INTO QueryHistory (QueryKey, Input, Model, Result, SavedAt)
        VALUES (@key, @input, @model, @result, @savedAt)
        ON CONFLICT (QueryKey, Model) DO UPDATE SET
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
            connection.Execute(CreateTableSql);
            _available = true;
        }
        catch (Exception ex)
        {
            Debug.WriteLine($"初始化查询历史数据库失败（{DatabasePath}）: {ex.Message}");
        }
    }

    public async Task<HistoryHit?> FindAsync(string input, string model, CancellationToken ct = default)
    {
        if (!_available) return null;

        try
        {
            await using var connection = new SqliteConnection(_connectionString);
            var row = await connection.QuerySingleOrDefaultAsync<Row>(
                new CommandDefinition(FindSql, new { key = NormalizeKey(input), model }, cancellationToken: ct));

            if (row is null) return null;

            var savedAt = DateTimeOffset.TryParse(
                row.SavedAt, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out var parsed)
                ? parsed
                : DateTimeOffset.MinValue;

            return new HistoryHit(row.Result, savedAt);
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

    public async Task SaveAsync(string input, string model, string result, CancellationToken ct = default)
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
}
