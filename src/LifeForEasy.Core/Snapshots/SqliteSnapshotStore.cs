using System.Text.Json;
using LifeForEasy.Core.Abstractions;
using Microsoft.Data.Sqlite;

namespace LifeForEasy.Core.Snapshots;

/// <summary>
/// 基于 SQLite 的快照存储。快照必须跨进程存活，
/// 否则"应用 → 关程序 → 再打开 → 还原"这条最基本的安全路径走不通。
/// </summary>
public sealed class SqliteSnapshotStore : ISnapshotStore, IDisposable
{
    private SqliteConnection _connection;
    private readonly object _gate = new();
    private bool _disposed;

    /// <summary>已解析的数据库绝对路径。供提权进程在同一路径上写库。</summary>
    public string DatabasePath { get; }

    /// <summary>
    /// 用指定数据库文件路径创建。目录不存在时自动创建。
    /// 连接显式声明 ReadWriteCreate，避免误配成只读模式；
    /// 打开前清掉文件「只读」属性并验证 WAL 侧文件可创建。
    /// </summary>
    public SqliteSnapshotStore(string databasePath)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(databasePath);

        var fullPath = Path.GetFullPath(databasePath);
        DatabasePath = fullPath;
        var directory = Path.GetDirectoryName(fullPath);
        if (!string.IsNullOrEmpty(directory))
        {
            Directory.CreateDirectory(directory);
        }

        EnsureNotReadOnly(fullPath);
        EnsureWalSidecarsCanBeCreated(fullPath);

        var builder = new SqliteConnectionStringBuilder
        {
            DataSource = fullPath,
            Mode = SqliteOpenMode.ReadWriteCreate,
            // 默认 30 秒忙等待：主进程与提权助手可能同时访问同一库文件，
            // 没有忙等待会直接返回 database is locked，表现为“写库失败”。
            DefaultTimeout = 30,
        };

        _connection = OpenConnection(builder.ToString());
    }

    private SqliteConnection OpenConnection(string connectionString)
    {
        var connection = new SqliteConnection(connectionString);
        connection.Open();
        using (var pragma = connection.CreateCommand())
        {
            pragma.CommandText = "PRAGMA busy_timeout=30000;";
            pragma.ExecuteNonQuery();
        }

        Initialize(connection);
        return connection;
    }

    /// <summary>
    /// 重建连接并重新读取数据库。提权助手在管理员进程中写入快照后调用，
    /// 避免主进程继续复用旧连接或旧读取状态。
    /// </summary>
    public void Reopen()
    {
        ThrowIfDisposed();

        lock (_gate)
        {
            _connection.Dispose();
            var builder = new SqliteConnectionStringBuilder
            {
                DataSource = DatabasePath,
                Mode = SqliteOpenMode.ReadWriteCreate,
                DefaultTimeout = 30,
            };
            _connection = OpenConnection(builder.ToString());
        }
    }

    /// <summary>文件被勾了「只读」时 SQLite 会以只读库打开，写入时报 SQLITE_READONLY。</summary>
    private static void EnsureNotReadOnly(string databasePath)
    {
        if (!File.Exists(databasePath))
        {
            return;
        }

        var attributes = File.GetAttributes(databasePath);
        if ((attributes & FileAttributes.ReadOnly) != 0)
        {
            File.SetAttributes(databasePath, attributes & ~FileAttributes.ReadOnly);
        }
    }

    /// <summary>
    /// WAL 模式会创建 <c>snapshots.db-wal</c> 与 <c>snapshots.db-shm</c>。
    /// 这里用随机后缀探针验证目录具备该能力，不截断已存在的真实侧文件。
    /// </summary>
    private static void EnsureWalSidecarsCanBeCreated(string databasePath)
    {
        foreach (var suffix in new[] { "-wal", "-shm" })
        {
            var probe = $"{databasePath}{suffix}-{Guid.NewGuid():N}.probe";
            using (var stream = File.Create(probe))
            {
                // 只验证可创建即可。
            }

            File.Delete(probe);
        }
    }

    private static void Initialize(SqliteConnection connection)
    {
        using var command = connection.CreateCommand();
        command.CommandText = """
            PRAGMA journal_mode=WAL;

            CREATE TABLE IF NOT EXISTS Snapshot (
                Id          TEXT PRIMARY KEY,
                CreatedAt   TEXT NOT NULL,
                Reason      TEXT NOT NULL
            );

            CREATE TABLE IF NOT EXISTS SnapshotEntry (
                SnapshotId  TEXT NOT NULL,
                TweakId     TEXT NOT NULL,
                PriorJson   TEXT NOT NULL,
                AppliedAt   TEXT NOT NULL,
                IsReverted  INTEGER NOT NULL DEFAULT 0,
                PRIMARY KEY (SnapshotId, TweakId),
                FOREIGN KEY (SnapshotId) REFERENCES Snapshot(Id) ON DELETE CASCADE
            );

            CREATE INDEX IF NOT EXISTS IX_SnapshotEntry_SnapshotId
                ON SnapshotEntry(SnapshotId);
            """;
        command.ExecuteNonQuery();

        // 旧库升级：多值绑定项需要额外保存附加绑定的原始值。
        // 已有数据库没有该列时补列；旧行该列为 NULL，读取后视为空列表。
        EnsureColumn(connection, "SnapshotEntry", "AdditionalPriorJson", "TEXT NULL");
    }

    /// <summary>确保表上存在指定列；不存在则追加。表名/列名均为内部常量，不接受外部输入。</summary>
    private static void EnsureColumn(
        SqliteConnection connection, string table, string column, string definition)
    {
        var exists = false;
        using (var info = connection.CreateCommand())
        {
            info.CommandText = $"PRAGMA table_info({table});";
            using var reader = info.ExecuteReader();
            while (reader.Read())
            {
                if (string.Equals(reader.GetString(1), column, StringComparison.OrdinalIgnoreCase))
                {
                    exists = true;
                    break;
                }
            }
        }

        if (exists)
        {
            return;
        }

        using var alter = connection.CreateCommand();
        alter.CommandText = $"ALTER TABLE {table} ADD COLUMN {column} {definition};";
        alter.ExecuteNonQuery();
    }

    /// <summary>保存快照。同 Id 覆盖。</summary>
    public void Save(Snapshot snapshot)
    {
        ArgumentNullException.ThrowIfNull(snapshot);
        ThrowIfDisposed();

        lock (_gate)
        {
            using var transaction = _connection.BeginTransaction();

            using (var delete = _connection.CreateCommand())
            {
                delete.Transaction = transaction;
                delete.CommandText = "DELETE FROM SnapshotEntry WHERE SnapshotId = $id;";
                delete.Parameters.AddWithValue("$id", snapshot.Id.ToString());
                delete.ExecuteNonQuery();
            }

            using (var header = _connection.CreateCommand())
            {
                header.Transaction = transaction;
                header.CommandText = """
                    INSERT INTO Snapshot (Id, CreatedAt, Reason)
                    VALUES ($id, $createdAt, $reason)
                    ON CONFLICT(Id) DO UPDATE SET
                        CreatedAt = excluded.CreatedAt,
                        Reason    = excluded.Reason;
                    """;
                header.Parameters.AddWithValue("$id", snapshot.Id.ToString());
                header.Parameters.AddWithValue("$createdAt", snapshot.CreatedAt.ToString("O"));
                header.Parameters.AddWithValue("$reason", snapshot.Reason);
                header.ExecuteNonQuery();
            }

            foreach (var entry in snapshot.Entries)
            {
                using var insert = _connection.CreateCommand();
                insert.Transaction = transaction;
                insert.CommandText = """
                    INSERT INTO SnapshotEntry
                        (SnapshotId, TweakId, PriorJson, AppliedAt, IsReverted, AdditionalPriorJson)
                    VALUES ($sid, $tid, $prior, $appliedAt, $reverted, $extraPrior);
                    """;
                insert.Parameters.AddWithValue("$sid", snapshot.Id.ToString());
                insert.Parameters.AddWithValue("$tid", entry.TweakId);
                insert.Parameters.AddWithValue("$prior", entry.PriorValue.ToJson());
                insert.Parameters.AddWithValue("$appliedAt", entry.AppliedAt.ToString("O"));
                insert.Parameters.AddWithValue("$reverted", entry.IsReverted ? 1 : 0);
                insert.Parameters.AddWithValue(
                    "$extraPrior",
                    entry.AdditionalPriorValues.Count == 0
                        ? DBNull.Value
                        : Snapshot.SerializeRawValues(entry.AdditionalPriorValues));
                insert.ExecuteNonQuery();
            }

            transaction.Commit();
        }
    }

    /// <summary>按 Id 获取快照。</summary>
    public Snapshot? Get(Guid id)
    {
        ThrowIfDisposed();

        lock (_gate)
        {
            using var command = _connection.CreateCommand();
            command.CommandText = """
                SELECT Id, CreatedAt, Reason FROM Snapshot WHERE Id = $id;
                """;
            command.Parameters.AddWithValue("$id", id.ToString());

            using var reader = command.ExecuteReader();
            if (!reader.Read())
            {
                return null;
            }

            var createdAt = DateTimeOffset.Parse(reader.GetString(1));
            var reason = reader.GetString(2);
            reader.Close();

            return new Snapshot(id, createdAt, reason, ReadEntries(id));
        }
    }

    /// <summary>获取全部快照，按创建时间倒序。</summary>
    public IReadOnlyList<Snapshot> All()
    {
        ThrowIfDisposed();

        lock (_gate)
        {
            var headers = new List<(Guid Id, DateTimeOffset CreatedAt, string Reason)>();

            using (var command = _connection.CreateCommand())
            {
                command.CommandText = """
                    SELECT Id, CreatedAt, Reason FROM Snapshot ORDER BY CreatedAt DESC;
                    """;
                using var reader = command.ExecuteReader();
                while (reader.Read())
                {
                    headers.Add((
                        Guid.Parse(reader.GetString(0)),
                        DateTimeOffset.Parse(reader.GetString(1)),
                        reader.GetString(2)));
                }
            }

            return headers
                .Select(h => new Snapshot(h.Id, h.CreatedAt, h.Reason, ReadEntries(h.Id)))
                .ToList();
        }
    }

    /// <summary>删除快照及其条目。</summary>
    public void Delete(Guid id)
    {
        ThrowIfDisposed();

        lock (_gate)
        {
            using var transaction = _connection.BeginTransaction();

            using (var entries = _connection.CreateCommand())
            {
                entries.Transaction = transaction;
                entries.CommandText = "DELETE FROM SnapshotEntry WHERE SnapshotId = $id;";
                entries.Parameters.AddWithValue("$id", id.ToString());
                entries.ExecuteNonQuery();
            }

            using (var header = _connection.CreateCommand())
            {
                header.Transaction = transaction;
                header.CommandText = "DELETE FROM Snapshot WHERE Id = $id;";
                header.Parameters.AddWithValue("$id", id.ToString());
                header.ExecuteNonQuery();
            }

            transaction.Commit();
        }
    }

    private List<SnapshotEntry> ReadEntries(Guid snapshotId)
    {
        var entries = new List<SnapshotEntry>();

        using var command = _connection.CreateCommand();
        command.CommandText = """
            SELECT TweakId, PriorJson, AppliedAt, IsReverted, AdditionalPriorJson
            FROM SnapshotEntry
            WHERE SnapshotId = $id
            ORDER BY AppliedAt ASC;
            """;
        command.Parameters.AddWithValue("$id", snapshotId.ToString());

        using var reader = command.ExecuteReader();
        while (reader.Read())
        {
            entries.Add(new SnapshotEntry(
                reader.GetString(0),
                RawValue.FromJson(reader.GetString(1)),
                DateTimeOffset.Parse(reader.GetString(2)))
            {
                IsReverted = reader.GetInt32(3) != 0,
                AdditionalPriorValues = reader.IsDBNull(4)
                    ? []
                    : Snapshot.ParseRawValues(reader.GetString(4)),
            });
        }

        return entries;
    }

    private void ThrowIfDisposed()
    {
        if (_disposed)
        {
            throw new ObjectDisposedException(nameof(SqliteSnapshotStore));
        }
    }

    /// <summary>释放数据库连接。</summary>
    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        _connection.Dispose();
    }
}
