using Microsoft.Data.Sqlite;

namespace Personnel.Data;

public class DatabaseContext {
    public string DatabasePath { get; }
    private readonly string connectionString;

    public DatabaseContext(string? databasePath = null) {
        DatabasePath = Path.GetFullPath(databasePath
            ?? Environment.GetEnvironmentVariable("PERSONNEL_DB_PATH")
            ?? Path.Combine(AppContext.BaseDirectory, "personnel.db"));
        connectionString = new SqliteConnectionStringBuilder {
            DataSource = DatabasePath, ForeignKeys = true, Pooling = false
        }.ToString();
    }

    public SqliteConnection CreateConnection() => new(connectionString);

    public void InitializeDatabase() {
        using var connection = CreateConnection();
        connection.Open();
        using var transaction = connection.BeginTransaction();
        using var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = "CREATE TABLE IF NOT EXISTS SchemaMigrations (Version INTEGER PRIMARY KEY);";
        command.ExecuteNonQuery();
        command.CommandText = "SELECT COALESCE(MAX(Version), 0) FROM SchemaMigrations;";
        var version = Convert.ToInt32(command.ExecuteScalar());
        if (version > 1) throw new InvalidDataException("БД создана более новой версией приложения.");
        if (version == 0) {
            using var stream = typeof(DatabaseContext).Assembly.GetManifestResourceStream("Personnel.Data.Migrations.001_initial.sql")
                ?? throw new InvalidOperationException("SQL-миграция не найдена.");
            using var reader = new StreamReader(stream);
            command.CommandText = reader.ReadToEnd();
            command.ExecuteNonQuery();
            command.CommandText = "INSERT INTO SchemaMigrations (Version) VALUES (1);";
            command.ExecuteNonQuery();
        }
        transaction.Commit();
    }
}
