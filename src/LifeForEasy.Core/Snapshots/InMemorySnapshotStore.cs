namespace LifeForEasy.Core.Snapshots;

/// <summary>内存快照存储，用于单元测试。</summary>
public sealed class InMemorySnapshotStore : ISnapshotStore
{
    private readonly Dictionary<Guid, Snapshot> _store = [];

    public void Save(Snapshot snapshot)
    {
        ArgumentNullException.ThrowIfNull(snapshot);
        _store[snapshot.Id] = snapshot;
    }

    public Snapshot? Get(Guid id) => _store.TryGetValue(id, out var s) ? s : null;

    public IReadOnlyList<Snapshot> All()
        => _store.Values.OrderByDescending(s => s.CreatedAt).ToList();

    public void Delete(Guid id) => _store.Remove(id);
}