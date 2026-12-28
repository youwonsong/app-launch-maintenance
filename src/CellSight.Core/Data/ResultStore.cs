using Microsoft.Data.Sqlite;

namespace CellSight.Core.Data;

public sealed record InspectionRecord(
    DateTimeOffset Time, string File, string Inspector, double Score, double Threshold, bool Rejected,
    double? CoatingWidthMm);

/// <summary>Keeps every decision, with the threshold in force at the time, in a SQLite file.</summary>
public sealed class ResultStore : IDisposable
{
    private readonly SqliteConnection _connection;

    public ResultStore(string path)
    {
        _connection = new SqliteConnection(
            new SqliteConnectionStringBuilder { DataSource = path, Pooling = false }.ToString());
        _connection.Open();
        using var command = _connection.CreateCommand();
        command.CommandText = """
            PRAGMA journal_mode = WAL;
            PRAGMA synchronous = NORMAL;
            CREATE TABLE IF NOT EXISTS inspection (
                id INTEGER PRIMARY KEY,
                time TEXT NOT NULL,
                file TEXT NOT NULL,
                inspector TEXT NOT NULL,
                score REAL NOT NULL,
                threshold REAL NOT NULL,
                rejected INTEGER NOT NULL,
                coating_width_mm REAL
            )
            """;
        command.ExecuteNonQuery();
    }

    public void Add(InspectionRecord record)
    {
        using var command = _connection.CreateCommand();
        command.CommandText = """
            INSERT INTO inspection (time, file, inspector, score, threshold, rejected, coating_width_mm)
            VALUES ($time, $file, $inspector, $score, $threshold, $rejected, $width)
            """;
        command.Parameters.AddWithValue("$time", record.Time.ToUniversalTime().ToString("O"));
        command.Parameters.AddWithValue("$file", record.File);
        command.Parameters.AddWithValue("$inspector", record.Inspector);
        command.Parameters.AddWithValue("$score", record.Score);
        command.Parameters.AddWithValue("$threshold", record.Threshold);
        command.Parameters.AddWithValue("$rejected", record.Rejected);
        command.Parameters.AddWithValue("$width", (object?)record.CoatingWidthMm ?? DBNull.Value);
        command.ExecuteNonQuery();
    }

    public (int Total, int Rejected) Count()
    {
        using var command = _connection.CreateCommand();
        command.CommandText = "SELECT COUNT(*), COALESCE(SUM(rejected), 0) FROM inspection";
        using var reader = command.ExecuteReader();
        reader.Read();
        return (reader.GetInt32(0), reader.GetInt32(1));
    }

    public void Dispose() => _connection.Dispose();
}
