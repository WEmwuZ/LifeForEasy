namespace LifeForEasy.Core.Snapshots;

/// <summary>快照存储抽象。</summary>
public interface ISnapshotStore
{
    /// <summary>
    /// 数据库文件路径（仅持久化实现提供，用于把快照写入交给已提权进程）。
    /// 内存实现返回 null。
    /// </summary>
    string? DatabasePath => null;

    /// <summary>保存快照。同 Id 覆盖。</summary>
    void Save(Snapshot snapshot);

    /// <summary>按 Id 获取，不存在返回 null。</summary>
    Snapshot? Get(Guid id);

    /// <summary>获取全部快照，按创建时间倒序。</summary>
    IReadOnlyList<Snapshot> All();

    /// <summary>删除指定快照。</summary>
    void Delete(Guid id);
}
