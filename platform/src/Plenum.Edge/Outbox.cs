using Microsoft.Data.Sqlite;
using Microsoft.Extensions.Options;

namespace Plenum.Edge;

public sealed record OutboxMessage(long Id, string Type, byte[] Body);

/// <summary>
/// Messages wait here, in a file, until IoT Hub has confirmed them. An internet outage or a restart loses nothing.
/// </summary>
public sealed class Outbox : IDisposable
{
    private readonly SqliteConnection connection;
    private readonly int limit;
    private readonly Lock gate = new();
    private readonly SemaphoreSlim arrived = new(0, 1);

    public Outbox(IOptions<EdgeOptions> options)
    {
        limit = options.Value.OutboxLimit;
        connection = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = options.Value.OutboxPath, Pooling = false }.ToString());
        connection.Open();
        Execute("PRAGMA journal_mode = WAL");
        Execute("PRAGMA synchronous = FULL");
        Execute("CREATE TABLE IF NOT EXISTS Messages (Id INTEGER PRIMARY KEY AUTOINCREMENT, Type TEXT NOT NULL, Body BLOB NOT NULL)");
    }

    /// <summary>Adds a message and returns how many old ones had to go to stay within the limit.</summary>
    public int Add(string type, byte[] body)
    {
        lock (gate)
        {
            Execute("INSERT INTO Messages (Type, Body) VALUES ($type, $body)", ("$type", type), ("$body", body));
            var dropped = Execute("DELETE FROM Messages WHERE Id <= (SELECT MAX(Id) FROM Messages) - $limit", ("$limit", limit));
            if (arrived.CurrentCount == 0) arrived.Release();
            return dropped;
        }
    }

    public IReadOnlyList<OutboxMessage> Oldest(int count)
    {
        lock (gate)
        {
            using var command = Command("SELECT Id, Type, Body FROM Messages ORDER BY Id LIMIT $count", ("$count", count));
            using var reader = command.ExecuteReader();
            var messages = new List<OutboxMessage>();
            while (reader.Read())
                messages.Add(new OutboxMessage(reader.GetInt64(0), reader.GetString(1), reader.GetFieldValue<byte[]>(2)));
            return messages;
        }
    }

    public void Remove(long id)
    {
        lock (gate) Execute("DELETE FROM Messages WHERE Id = $id", ("$id", id));
    }

    /// <summary>Completes when a message has been added, or after the timeout.</summary>
    public Task WaitAsync(TimeSpan timeout, CancellationToken stop) => arrived.WaitAsync(timeout, stop);

    public void Dispose()
    {
        connection.Dispose();
        arrived.Dispose();
    }

    private int Execute(string sql, params (string Name, object Value)[] parameters)
    {
        using var command = Command(sql, parameters);
        return command.ExecuteNonQuery();
    }

    private SqliteCommand Command(string sql, params (string Name, object Value)[] parameters)
    {
        var command = connection.CreateCommand();
        command.CommandText = sql;
        foreach (var (name, value) in parameters) command.Parameters.AddWithValue(name, value);
        return command;
    }
}
