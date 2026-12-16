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
    private readonly SqliteConnection _connection;
    private readonly object _gate = new();
    private bool _disposed;

    /// <summary>
    /// 用指定数据库文件路径创建。目录不存在时自动创建。
    /// 连接显式声明 ReadWriteCreate，避免误配成只读模式；
    /// 打开前清掉文件「只读」属性并验证 WAL 侧文件可创建。
    /// </summary>
    public SqliteSnapshotStore(string databasePath)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(databasePath);

        var fullPath = Path.GetFullPath(databasePath);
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
        };

        _connection = new SqliteConnection(builder.ToString());
        _connection.Open();
        Initialize();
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

    private void Initialize()
    {
        using var command = _connection.CreateCommand();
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
                        (SnapshotId, TweakId, PriorJson, AppliedAt, IsReverted)
                    VALUES ($sid, $tid, $prior, $appliedAt, $reverted);
                    """;
                insert.Parameters.AddWithValue("$sid", snapshot.Id.ToString());
                insert.Parameters.AddWithValue("$tid", entry.TweakId);
                insert.Parameters.AddWithValue("$prior", entry.PriorValue.ToJson());
                insert.Parameters.AddWithValue("$appliedAt", entry.AppliedAt.ToString("O"));
                insert.Parameters.AddWithValue("$reverted", entry.IsReverted ? 1 : 0);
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
            SELECT TweakId, PriorJson, AppliedAt, IsReverted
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
