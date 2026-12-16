using LifeForEasy.Core.Abstractions;
using LifeForEasy.Core.Snapshots;
using Xunit;

namespace LifeForEasy.Tests;

/// <summary>
/// SQLite 快照存储测试。包含跨实例读取，验证持久化有效。
/// 使用独立集合禁用并行执行：SQLite 文件被并发打开时容易互相干扰。
/// </summary>
[Collection("Sqlite")]
public sealed class SnapshotStoreTests : IDisposable
{
    // 每个测试实例独立库文件，避免并行/顺序相关的文件竞争。
    // 放在工作区内而不是系统临时目录：临时目录在受限环境下可能不可写。
    private readonly string _dbPath = Path.Combine(
        AppContext.BaseDirectory,
        "testdata",
        Guid.NewGuid().ToString("N"),
        "snapshots.db");

    [Fact]
    public void 快照应能持久化并跨实例读取()
    {
        var id = Guid.NewGuid();
        var entry = new SnapshotEntry("Explorer.Test", RawValue.Dword(3), DateTimeOffset.UtcNow);
        var snapshot = new Snapshot(id, DateTimeOffset.UtcNow, "test-reason", [entry]);

        using (var store = new SqliteSnapshotStore(_dbPath))
        {
            store.Save(snapshot);
        }

        // 新建实例，模拟进程重启。
        using var reopened = new SqliteSnapshotStore(_dbPath);
        var loaded = reopened.Get(id);

        Assert.NotNull(loaded);
        Assert.Equal("test-reason", loaded!.Reason);
        Assert.Single(loaded.Entries);
        Assert.Equal("Explorer.Test", loaded.Entries[0].TweakId);
        Assert.Equal(3, loaded.Entries[0].PriorValue.Number);
        Assert.Equal(RawValueKind.DWord, loaded.Entries[0].PriorValue.Kind);
    }

    [Fact]
    public void 应能保存回滚标记()
    {
        var id = Guid.NewGuid();
        var snapshot = new Snapshot(id, DateTimeOffset.UtcNow, "mark", [
            new SnapshotEntry("A", RawValue.Dword(1), DateTimeOffset.UtcNow),
            new SnapshotEntry("B", RawValue.Dword(2), DateTimeOffset.UtcNow) { IsReverted = true },
        ]);

        using var store = new SqliteSnapshotStore(_dbPath);
        store.Save(snapshot);

        var loaded = store.Get(id)!;
        Assert.False(loaded.Entries.First(e => e.TweakId == "A").IsReverted);
        Assert.True(loaded.Entries.First(e => e.TweakId == "B").IsReverted);
    }

    [Fact]
    public void 重复保存同一快照应覆盖而不是重复()
    {
        var id = Guid.NewGuid();
        using var store = new SqliteSnapshotStore(_dbPath);

        store.Save(new Snapshot(id, DateTimeOffset.UtcNow, "v1", [
            new SnapshotEntry("A", RawValue.Dword(1), DateTimeOffset.UtcNow),
        ]));

        store.Save(new Snapshot(id, DateTimeOffset.UtcNow, "v2", [
            new SnapshotEntry("A", RawValue.Dword(9), DateTimeOffset.UtcNow),
        ]));

        var loaded = store.Get(id)!;
        Assert.Equal("v2", loaded.Reason);
        Assert.Single(loaded.Entries);
        Assert.Equal(9, loaded.Entries[0].PriorValue.Number);
    }

    [Fact]
    public void 删除应移除快照与条目()
    {
        var id = Guid.NewGuid();
        using var store = new SqliteSnapshotStore(_dbPath);

        store.Save(new Snapshot(id, DateTimeOffset.UtcNow, "del", [
            new SnapshotEntry("A", RawValue.Dword(1), DateTimeOffset.UtcNow),
        ]));

        store.Delete(id);

        Assert.Null(store.Get(id));
        Assert.Empty(store.All());
    }

    [Fact]
    public void 全部快照应按时间倒序返回()
    {
        using var store = new SqliteSnapshotStore(_dbPath);
        var older = DateTimeOffset.UtcNow.AddMinutes(-10);
        var newer = DateTimeOffset.UtcNow;

        store.Save(new Snapshot(Guid.NewGuid(), older, "老", []));
        store.Save(new Snapshot(Guid.NewGuid(), newer, "新", []));

        var all = store.All();
        Assert.Equal("新", all[0].Reason);
    }

    public void Dispose()
    {
        // 删除整个临时目录，连同 -wal/-shm 一起清理。
        try
        {
            var directory = System.IO.Path.GetDirectoryName(_dbPath);
            if (!string.IsNullOrEmpty(directory) && Directory.Exists(directory))
            {
                Directory.Delete(directory, recursive: true);
            }
        }
        catch (IOException)
        {
            // 清理失败不影响测试结论。
        }
    }
}