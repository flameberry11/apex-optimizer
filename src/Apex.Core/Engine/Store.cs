using System.Globalization;
using System.Text.Json;
using Microsoft.Data.Sqlite;

namespace Apex.Core.Engine;

public static class AppPaths
{
    public static string DataDir { get; set; } =
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "APEX Optimizer");
    public static string Database => Path.Combine(DataDir, "apex.db");
    public static string Backups => Path.Combine(DataDir, "Backups");
    public static string Log => Path.Combine(DataDir, "apex.log");
}

public static class Log
{
    static readonly Lock Gate = new();
    public static void Write(string message)
    {
        lock (Gate)
        {
            try
            {
                Directory.CreateDirectory(AppPaths.DataDir);
                var f = new FileInfo(AppPaths.Log);
                if (f.Exists && f.Length > 2_000_000) f.MoveTo(AppPaths.Log + ".old", true);
                File.AppendAllText(AppPaths.Log, $"{DateTime.Now:yyyy-MM-dd HH:mm:ss.fff} {message}{Environment.NewLine}");
            }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
        }
    }
    public static void Error(string where, Exception e) => Write($"ERROR {where}: {e.GetType().Name}: {e.Message}");
}

public sealed record BenchmarkRecord(long Id, string Metric, string Unit, bool HigherIsBetter, string Tag, double[] Trials, DateTime CreatedUtc)
{
    public double Mean => Trials.Length == 0 ? 0 : Trials.Average();
}

/// <summary>SQLite persistence for the change journal, benchmark history and settings.</summary>
public sealed class Store
{
    readonly string _connection;

    public Store(string path)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        _connection = new SqliteConnectionStringBuilder { DataSource = path, Pooling = true }.ToString();
        using var c = Open();
        Exec(c, """
            PRAGMA journal_mode=WAL;
            CREATE TABLE IF NOT EXISTS journal(id INTEGER PRIMARY KEY AUTOINCREMENT, tweak TEXT NOT NULL, name TEXT NOT NULL,
              option TEXT NOT NULL, before TEXT NOT NULL, after TEXT, state INTEGER NOT NULL, temp INTEGER NOT NULL,
              batch TEXT NOT NULL, created TEXT NOT NULL, error TEXT);
            CREATE INDEX IF NOT EXISTS ix_journal ON journal(tweak, state);
            CREATE TABLE IF NOT EXISTS bench(id INTEGER PRIMARY KEY AUTOINCREMENT, metric TEXT NOT NULL, unit TEXT NOT NULL,
              higher INTEGER NOT NULL, tag TEXT NOT NULL, trials TEXT NOT NULL, created TEXT NOT NULL);
            CREATE TABLE IF NOT EXISTS kv(key TEXT PRIMARY KEY, value TEXT NOT NULL);
            """);
    }

    SqliteConnection Open()
    {
        var c = new SqliteConnection(_connection);
        c.Open();
        Exec(c, "PRAGMA busy_timeout=4000; PRAGMA synchronous=FULL;");
        return c;
    }

    static int Exec(SqliteConnection c, string sql, params (string, object?)[] args)
    {
        using var cmd = Command(c, sql, args);
        return cmd.ExecuteNonQuery();
    }

    static SqliteCommand Command(SqliteConnection c, string sql, (string, object?)[] args)
    {
        var cmd = c.CreateCommand();
        cmd.CommandText = sql;
        foreach (var (n, v) in args) cmd.Parameters.AddWithValue(n, v ?? DBNull.Value);
        return cmd;
    }

    static DateTime Time(string s) => DateTime.Parse(s, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind);

    public long JournalBegin(string tweak, string name, string option, string before, bool temporary, string batch)
    {
        using var c = Open();
        using var cmd = Command(c, """
            INSERT INTO journal(tweak,name,option,before,state,temp,batch,created) VALUES($t,$n,$o,$b,0,$p,$g,$c);
            SELECT last_insert_rowid();
            """, [("$t", tweak), ("$n", name), ("$o", option), ("$b", before), ("$p", temporary ? 1 : 0), ("$g", batch), ("$c", DateTime.UtcNow.ToString("o"))]);
        return (long)cmd.ExecuteScalar()!;
    }

    public void JournalSet(long id, JournalState state, string? after = null, string? error = null)
    {
        using var c = Open();
        Exec(c, "UPDATE journal SET state=$s, after=COALESCE($a,after), error=$e WHERE id=$i", ("$s", (int)state), ("$a", after), ("$e", error), ("$i", id));
    }

    /// <summary>Closes every open entry of a tweak after its original state was restored.</summary>
    public void JournalClose(string tweak)
    {
        using var c = Open();
        Exec(c, "UPDATE journal SET state=2 WHERE tweak=$t AND state IN (0,1)", ("$t", tweak));
    }

    public List<JournalEntry> Journal(bool openOnly = false, int limit = 1000)
    {
        using var c = Open();
        using var cmd = Command(c, $"SELECT id,tweak,name,option,before,after,state,temp,batch,created,error FROM journal {(openOnly ? "WHERE state IN (0,1)" : "")} ORDER BY id DESC LIMIT $l", [("$l", limit)]);
        using var r = cmd.ExecuteReader();
        var list = new List<JournalEntry>();
        while (r.Read())
            list.Add(new(r.GetInt64(0), r.GetString(1), r.GetString(2), r.GetString(3), r.GetString(4), r.IsDBNull(5) ? null : r.GetString(5),
                (JournalState)r.GetInt32(6), r.GetInt32(7) == 1, r.GetString(8), Time(r.GetString(9)), r.IsDBNull(10) ? null : r.GetString(10)));
        return list;
    }

    public void AddBenchmark(string metric, string unit, bool higherIsBetter, string tag, double[] trials)
    {
        using var c = Open();
        Exec(c, "INSERT INTO bench(metric,unit,higher,tag,trials,created) VALUES($m,$u,$h,$t,$v,$c)", ("$m", metric), ("$u", unit),
            ("$h", higherIsBetter ? 1 : 0), ("$t", tag), ("$v", JsonSerializer.Serialize(trials)), ("$c", DateTime.UtcNow.ToString("o")));
    }

    public List<BenchmarkRecord> Benchmarks(string? metric = null, int limit = 500)
    {
        using var c = Open();
        using var cmd = Command(c, "SELECT id,metric,unit,higher,tag,trials,created FROM bench WHERE $m IS NULL OR metric=$m ORDER BY id DESC LIMIT $l", [("$m", metric), ("$l", limit)]);
        using var r = cmd.ExecuteReader();
        var list = new List<BenchmarkRecord>();
        while (r.Read())
            list.Add(new(r.GetInt64(0), r.GetString(1), r.GetString(2), r.GetInt32(3) == 1, r.GetString(4),
                JsonSerializer.Deserialize<double[]>(r.GetString(5))!, Time(r.GetString(6))));
        return list;
    }

    public T Get<T>(string key, T fallback)
    {
        using var c = Open();
        using var cmd = Command(c, "SELECT value FROM kv WHERE key=$k", [("$k", key)]);
        if (cmd.ExecuteScalar() is not string s) return fallback;
        try { return JsonSerializer.Deserialize<T>(s) ?? fallback; }
        catch (JsonException) { return fallback; }
    }

    public void Set<T>(string key, T value)
    {
        using var c = Open();
        Exec(c, "INSERT INTO kv(key,value) VALUES($k,$v) ON CONFLICT(key) DO UPDATE SET value=excluded.value", ("$k", key), ("$v", JsonSerializer.Serialize(value)));
    }
}
