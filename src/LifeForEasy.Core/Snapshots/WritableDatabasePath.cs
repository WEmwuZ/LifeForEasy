namespace LifeForEasy.Core.Snapshots;

/// <summary>
/// 解析一个对当前运行账户确实可写的 SQLite 数据库路径。
///
/// 出现 "attempt to write a readonly database" 的常见原因都在这里逐项排除：
///   1. 目录不存在或当前账户无写权限；
///   2. 数据库落在 Program Files / ProgramData 等受保护目录；
///   3. 已有的数据库文件属性被勾了「只读」；
///   4. WAL 模式下目录无法创建 -wal / -shm 侧文件。
///
/// 逐个尝试候选目录，返回第一个通过全部检查的；全失败返回 null，
/// 由调用方退化为内存存储，保证优化功能仍可用。
/// </summary>
public static class WritableDatabasePath
{
    /// <summary>数据库文件名。迁移时保持同名，便于找回已有快照。</summary>
    public const string DatabaseFileName = "snapshots.db";

    /// <summary>从一个或多个候选目录里解析可写数据库路径。</summary>
    public static string? Resolve(IEnumerable<string> candidateDirectories)
    {
        ArgumentNullException.ThrowIfNull(candidateDirectories);

        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        foreach (var raw in candidateDirectories)
        {
            if (string.IsNullOrWhiteSpace(raw))
            {
                continue;
            }

            string directory;
            try
            {
                directory = Path.GetFullPath(raw.Trim());
            }
            catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException)
            {
                continue;
            }

            if (!seen.Add(directory) || IsProtected(directory))
            {
                continue;
            }

            if (TryEnsureWritable(directory, out var databasePath))
            {
                return databasePath;
            }
        }

        return null;
    }

    /// <summary>Program Files / ProgramData / Windows 这类目录对普通账户不可写，直接跳过。</summary>
    private static bool IsProtected(string directory)
    {
        string? programFiles = null;
        string? programData = null;
        string? windows = null;

        try
        {
            programFiles = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles);
            programData = Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData);
            windows = Environment.GetFolderPath(Environment.SpecialFolder.Windows);
        }
        catch (Exception)
        {
            // 取不到系统目录时不据此判定，交给后面的可写探针决定。
        }

        return IsUnder(directory, programFiles)
            || IsUnder(directory, programData)
            || IsUnder(directory, windows);
    }

    private static bool IsUnder(string path, string? parent)
        => !string.IsNullOrWhiteSpace(parent)
            && path.StartsWith(Path.GetFullPath(parent.Trim()), StringComparison.OrdinalIgnoreCase);

    private static bool TryEnsureWritable(string directory, out string databasePath)
    {
        databasePath = Path.Combine(directory, DatabaseFileName);

        try
        {
            Directory.CreateDirectory(directory);

            // 1) 目录写权限：能建文件、能删文件，才算具备写权限。
            var probe = Path.Combine(directory, $"write-probe-{Guid.NewGuid():N}.tmp");
            File.WriteAllText(probe, "probe");
            File.Delete(probe);

            // 2) WAL 模式要求目录能创建 -wal / -shm 侧文件。
            //    用带随机后缀的探针验证同一种能力，绝不触碰已存在的真实 WAL 侧文件
            //    （截断它们会破坏未合并的事务数据）。
            foreach (var suffix in new[] { "-wal", "-shm" })
            {
                var sidecarProbe = $"{databasePath}{suffix}-{Guid.NewGuid():N}.probe";
                using (var stream = File.Create(sidecarProbe))
                {
                    // 只验证可创建即可。
                }

                File.Delete(sidecarProbe);
            }

            // 3) 已有数据库文件不能带「只读」属性。
            if (File.Exists(databasePath))
            {
                var attributes = File.GetAttributes(databasePath);
                if ((attributes & FileAttributes.ReadOnly) != 0)
                {
                    File.SetAttributes(databasePath, attributes & ~FileAttributes.ReadOnly);
                }
            }

            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
        {
            return false;
        }
    }
}
