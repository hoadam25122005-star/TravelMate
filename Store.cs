using System.Text.Json;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.Diagnostics.HealthChecks;

namespace TravelMate;

public sealed class Store
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);
    private readonly string connectionString;

    public Store(IConfiguration config, IWebHostEnvironment environment)
    {
        var directory = Path.GetFullPath(config["TravelMate:DataDirectory"] ??
            Path.Combine(environment.ContentRootPath, "App_Data"));
        Directory.CreateDirectory(directory);
        connectionString = new SqliteConnectionStringBuilder
        {
            DataSource = Path.Combine(directory, "travelmate.db"),
            DefaultTimeout = 15
        }.ToString();
        using var connection = Open();
        using var command = connection.CreateCommand();
        command.CommandText = """
            PRAGMA journal_mode=WAL;
            CREATE TABLE IF NOT EXISTS state (id INTEGER PRIMARY KEY CHECK(id = 1), json TEXT NOT NULL);
            INSERT OR IGNORE INTO state VALUES (1, '{}');
            CREATE TABLE IF NOT EXISTS files (id TEXT PRIMARY KEY, content BLOB NOT NULL);
            CREATE TABLE IF NOT EXISTS audit (
                id INTEGER PRIMARY KEY, created TEXT NOT NULL, user_id TEXT, action TEXT NOT NULL, trip_id TEXT
            );
            CREATE TABLE IF NOT EXISTS settings (name TEXT PRIMARY KEY, value TEXT NOT NULL);
            """;
        command.ExecuteNonQuery();
    }

    private SqliteConnection Open()
    {
        var connection = new SqliteConnection(connectionString);
        connection.Open();
        return connection;
    }

    public T Read<T>(Func<State, T> query)
    {
        using var connection = Open();
        return query(Load(connection, null));
    }

    public T Write<T>(Func<State, Transaction, T> update, string? action = null, Guid? actor = null)
    {
        using var connection = Open();
        using var sql = connection.BeginTransaction(deferred: false);
        var tx = new Transaction(connection, sql);
        var state = Load(connection, sql);
        var result = update(state, tx);
        if (action is not null)
            tx.Audit(action, actor);
        using var command = tx.Command("UPDATE state SET json = @json WHERE id = 1");
        command.Parameters.AddWithValue("@json", JsonSerializer.Serialize(state, Json));
        command.ExecuteNonQuery();
        sql.Commit();
        return result;
    }

    private static State Load(SqliteConnection connection, SqliteTransaction? transaction)
    {
        using var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = "SELECT json FROM state WHERE id = 1";
        return JsonSerializer.Deserialize<State>((string)command.ExecuteScalar()!, Json)!;
    }

    public byte[] ReadFile(Guid id)
    {
        using var connection = Open();
        using var command = connection.CreateCommand();
        command.CommandText = "SELECT content FROM files WHERE id = @id";
        command.Parameters.AddWithValue("@id", id.ToString());
        return command.ExecuteScalar() as byte[] ?? throw new ApiError(404, "Không tìm thấy tệp.");
    }

    public string GetOrCreateSecret(string generated)
    {
        using var connection = Open();
        using var sql = connection.BeginTransaction();
        var tx = new Transaction(connection, sql);
        using var insert = tx.Command("INSERT OR IGNORE INTO settings VALUES ('jwt', @value)");
        insert.Parameters.AddWithValue("@value", generated);
        insert.ExecuteNonQuery();
        using var select = tx.Command("SELECT value FROM settings WHERE name = 'jwt'");
        var result = (string)select.ExecuteScalar()!;
        sql.Commit();
        return result;
    }

    public List<AuditEntry> Audit(int page, int size)
    {
        using var connection = Open();
        using var command = connection.CreateCommand();
        command.CommandText = "SELECT created, user_id, action, trip_id FROM audit ORDER BY id DESC LIMIT @size OFFSET @offset";
        command.Parameters.AddWithValue("@size", size);
        command.Parameters.AddWithValue("@offset", (long)(page - 1) * size);
        using var rows = command.ExecuteReader();
        var result = new List<AuditEntry>();
        while (rows.Read())
            result.Add(new(DateTimeOffset.Parse(rows.GetString(0)), rows.IsDBNull(1) ? null : rows.GetGuid(1),
                rows.GetString(2), rows.IsDBNull(3) ? null : rows.GetGuid(3)));
        return result;
    }

    public sealed class Transaction(SqliteConnection connection, SqliteTransaction transaction)
    {
        public Guid? TripId { get; set; }
        public Guid? Actor { get; set; }

        internal SqliteCommand Command(string sql)
        {
            var command = connection.CreateCommand();
            command.Transaction = transaction;
            command.CommandText = sql;
            return command;
        }

        public void PutFile(Guid id, byte[] content)
        {
            using var command = Command("INSERT INTO files VALUES (@id, @content)");
            command.Parameters.AddWithValue("@id", id.ToString());
            command.Parameters.Add("@content", SqliteType.Blob).Value = content;
            command.ExecuteNonQuery();
        }

        public void DeleteFile(Guid id)
        {
            using var command = Command("DELETE FROM files WHERE id = @id");
            command.Parameters.AddWithValue("@id", id.ToString());
            command.ExecuteNonQuery();
        }

        internal void Audit(string action, Guid? actor)
        {
            using var command = Command("INSERT INTO audit (created, user_id, action, trip_id) VALUES (@time, @user, @action, @trip)");
            command.Parameters.AddWithValue("@time", DateTimeOffset.UtcNow.ToString("O"));
            command.Parameters.AddWithValue("@user", (object?)(Actor ?? actor)?.ToString() ?? DBNull.Value);
            command.Parameters.AddWithValue("@trip", (object?)TripId?.ToString() ?? DBNull.Value);
            command.Parameters.AddWithValue("@action", action);
            command.ExecuteNonQuery();
        }
    }
}

public sealed class DatabaseHealth(Store store) : IHealthCheck
{
    public Task<HealthCheckResult> CheckHealthAsync(HealthCheckContext context, CancellationToken cancellationToken = default)
    {
        store.Read(state => state.Accounts.Count);
        return Task.FromResult(HealthCheckResult.Healthy());
    }
}
