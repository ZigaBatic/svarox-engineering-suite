using System.Data.Common;
using System.Globalization;
using Microsoft.Data.Sqlite;

namespace SEM.Database;

/// <summary>
/// Dostop do baze. Poslovna logika pozna samo ta vmesnik (Local First – Server Ready):
/// v fazi 10 se doda PostgreSQL izvedba brez sprememb servisov.
/// </summary>
public interface IDatabaseProvider
{
    string ProviderName { get; }
    /// <summary>Kratek opis za diagnostiko (npr. pot do datoteke).</summary>
    string Describe();
    DbConnection OpenConnection();
}

/// <summary>
/// SQLite na lokalnem disku (SRS: aktivna baza ne sme biti na omrežnem disku).
/// Vsaka povezava: foreign_keys = ON, busy_timeout 5 s. Datoteka: journal_mode = WAL.
/// </summary>
public sealed class SqliteDatabaseProvider : IDatabaseProvider
{
    public SqliteDatabaseProvider(string databaseFile)
    {
        DatabaseFile = Path.GetFullPath(databaseFile);
        ConnectionString = new SqliteConnectionStringBuilder
        {
            DataSource = DatabaseFile,
            Mode = SqliteOpenMode.ReadWriteCreate,
            ForeignKeys = true,
            Pooling = true,
        }.ToString();
    }

    public string ProviderName => "Sqlite";
    public string DatabaseFile { get; }
    public string ConnectionString { get; }

    public string Describe() => DatabaseFile;

    public DbConnection OpenConnection() => OpenSqlite();

    private SqliteConnection OpenSqlite()
    {
        Directory.CreateDirectory(Path.GetDirectoryName(DatabaseFile)!);
        var connection = new SqliteConnection(ConnectionString);
        connection.Open();
        using var cmd = connection.CreateCommand();
        cmd.CommandText = "PRAGMA busy_timeout = 5000;";
        cmd.ExecuteNonQuery();
        return connection;
    }

    /// <summary>Nastavi WAL (trajna lastnost datoteke). Vrne dejanski način.</summary>
    public string EnableWal()
    {
        using var connection = OpenSqlite();
        using var cmd = connection.CreateCommand();
        cmd.CommandText = "PRAGMA journal_mode = WAL;";
        return Convert.ToString(cmd.ExecuteScalar(), CultureInfo.InvariantCulture) ?? "";
    }

    /// <summary>
    /// Konsistentna kopija aktivne baze z VACUUM INTO (dovoljeno tudi med uporabo).
    /// Ciljna datoteka ne sme obstajati.
    /// </summary>
    public void BackupTo(string targetFile)
    {
        var target = Path.GetFullPath(targetFile);
        if (File.Exists(target))
            throw new IOException($"Varnostna kopija že obstaja: {target}");
        Directory.CreateDirectory(Path.GetDirectoryName(target)!);
        using var connection = OpenSqlite();
        using var cmd = connection.CreateCommand();
        cmd.CommandText = "VACUUM INTO $target;";
        cmd.Parameters.AddWithValue("$target", target);
        cmd.ExecuteNonQuery();
    }

    public static string UtcNow(TimeProvider? time = null) =>
        (time ?? TimeProvider.System).GetUtcNow().ToString("yyyy-MM-dd'T'HH:mm:ss.fff'Z'", CultureInfo.InvariantCulture);
}
