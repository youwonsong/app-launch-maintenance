using CellSight.Core.Line;
using Microsoft.Data.Sqlite;

namespace CellSight.Core.Data;

public sealed record InspectionRecord(
    DateTimeOffset Time, string Station, int Sheet, Verdict Verdict, double? Score, double Threshold,
    double Milliseconds, string Note);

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
                station TEXT NOT NULL,
                sheet INTEGER NOT NULL,
                verdict TEXT NOT NULL,
                score REAL,
                threshold REAL NOT NULL,
                milliseconds REAL NOT NULL,
                note TEXT NOT NULL
            )
            """;
        command.ExecuteNonQuery();
    }

    public void Add(InspectionRecord record)
    {
        using var command = _connection.CreateCommand();
        command.CommandText = """
            INSERT INTO inspection (time, station, sheet, verdict, score, threshold, milliseconds, note)
            VALUES ($time, $station, $sheet, $verdict, $score, $threshold, $milliseconds, $note)
            """;
        command.Parameters.AddWithValue("$time", record.Time.ToUniversalTime().ToString("O"));
        command.Parameters.AddWithValue("$station", record.Station);
        command.Parameters.AddWithValue("$sheet", record.Sheet);
        command.Parameters.AddWithValue("$verdict", record.Verdict.ToString());
        command.Parameters.AddWithValue("$score", (object?)record.Score ?? DBNull.Value);
        command.Parameters.AddWithValue("$threshold", record.Threshold);
        command.Parameters.AddWithValue("$milliseconds", record.Milliseconds);
        command.Parameters.AddWithValue("$note", record.Note);
        command.ExecuteNonQuery();
    }

    public int Count(string station, Verdict verdict)
    {
        using var command = _connection.CreateCommand();
        command.CommandText = "SELECT COUNT(*) FROM inspection WHERE station = $station AND verdict = $verdict";
        command.Parameters.AddWithValue("$station", station);
        command.Parameters.AddWithValue("$verdict", verdict.ToString());
        return Convert.ToInt32(command.ExecuteScalar());
    }

    public void Dispose() => _connection.Dispose();
}
