using Microsoft.Data.Sqlite;
using Tammoa.Enums;
using Tammoa.Models;

namespace Tammoa.Repositories;

public class ChatRepository : IChatRepository
{
    private readonly string _connectionString;

    public ChatRepository(string dbPath)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(dbPath))!);
        _connectionString = new SqliteConnectionStringBuilder { DataSource = dbPath, Pooling = true }.ToString();
        using var c = Open();
        using var cmd = c.CreateCommand();
        cmd.CommandText = """
            PRAGMA journal_mode = WAL;
            CREATE TABLE IF NOT EXISTS chat_message (
                seq INTEGER PRIMARY KEY AUTOINCREMENT,
                id TEXT NOT NULL UNIQUE,
                flow_id TEXT NOT NULL,
                role TEXT NOT NULL,
                text TEXT NOT NULL,
                run_id TEXT NULL,
                created_at TEXT NOT NULL);
            CREATE INDEX IF NOT EXISTS ix_chat_message_flow ON chat_message (flow_id, seq);
            """;
        cmd.ExecuteNonQuery();
    }

    private SqliteConnection Open()
    {
        var c = new SqliteConnection(_connectionString);
        c.Open();
        return c;
    }

    public IReadOnlyList<ChatMessage> List(string flowId, int limit)
    {
        using var c = Open();
        using var cmd = c.CreateCommand();
        cmd.CommandText = "SELECT id, flow_id, role, text, run_id, created_at FROM (SELECT * FROM chat_message WHERE flow_id = $f ORDER BY seq DESC LIMIT $n) ORDER BY seq";
        cmd.Parameters.AddWithValue("$f", flowId);
        cmd.Parameters.AddWithValue("$n", limit);
        using var r = cmd.ExecuteReader();
        var list = new List<ChatMessage>();
        while (r.Read())
            list.Add(new ChatMessage(r.GetString(0), r.GetString(1), Enum.Parse<ChatRole>(r.GetString(2)), r.GetString(3), r.IsDBNull(4) ? null : r.GetString(4),
                DateTimeOffset.Parse(r.GetString(5), System.Globalization.CultureInfo.InvariantCulture)));
        return list;
    }

    public void Add(ChatMessage m)
    {
        using var c = Open();
        using var cmd = c.CreateCommand();
        cmd.CommandText = "INSERT INTO chat_message (id, flow_id, role, text, run_id, created_at) VALUES ($id, $f, $role, $text, $run, $at)";
        cmd.Parameters.AddWithValue("$id", m.Id);
        cmd.Parameters.AddWithValue("$f", m.FlowId);
        cmd.Parameters.AddWithValue("$role", m.Role.ToString());
        cmd.Parameters.AddWithValue("$text", m.Text);
        cmd.Parameters.AddWithValue("$run", (object?)m.RunId ?? DBNull.Value);
        cmd.Parameters.AddWithValue("$at", m.CreatedAt.ToString("o"));
        cmd.ExecuteNonQuery();
    }

    public void Trim(string flowId, int keep)
    {
        using var c = Open();
        using var cmd = c.CreateCommand();
        cmd.CommandText = "DELETE FROM chat_message WHERE flow_id = $f AND seq NOT IN (SELECT seq FROM chat_message WHERE flow_id = $f ORDER BY seq DESC LIMIT $n)";
        cmd.Parameters.AddWithValue("$f", flowId);
        cmd.Parameters.AddWithValue("$n", keep);
        cmd.ExecuteNonQuery();
    }

    public void DeleteFlow(string flowId)
    {
        using var c = Open();
        using var cmd = c.CreateCommand();
        cmd.CommandText = "DELETE FROM chat_message WHERE flow_id = $f";
        cmd.Parameters.AddWithValue("$f", flowId);
        cmd.ExecuteNonQuery();
    }
}
