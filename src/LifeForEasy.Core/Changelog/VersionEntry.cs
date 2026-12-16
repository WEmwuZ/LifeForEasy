namespace LifeForEasy.Core.Changelog;

/// <summary>变更条目的类型。决定在界面上的分组标题与标记符号。</summary>
public enum ChangeKind
{
    /// <summary>新增功能。</summary>
    Added = 0,

    /// <summary>修复缺陷。</summary>
    Fixed = 1,

    /// <summary>改进。</summary>
    Improved = 2,

    /// <summary>移除。</summary>
    Removed = 3,
}

/// <summary>单条变更。</summary>
public sealed record ChangeItem(string Title, string Detail)
{
    /// <summary>标记符号。新增用 +，修复用 -。</summary>
    public string Marker => "+";

    /// <summary>是否带详细说明。</summary>
    public bool HasDetail => !string.IsNullOrWhiteSpace(Detail);
}

/// <summary>一组同类变更。</summary>
public sealed record ChangeSection(ChangeKind Kind, string Heading, IReadOnlyList<ChangeItem> Items)
{
    /// <summary>该组使用的标记符号。</summary>
    public string Marker => Kind switch
    {
        ChangeKind.Fixed => "-",
        ChangeKind.Removed => "-",
        _ => "+",
    };
}

/// <summary>一个版本的完整记录。</summary>
public sealed record VersionEntry(
    string Version,
    string ReleasedAt,
    bool IsCurrent,
    IReadOnlyList<ChangeSection> Sections)
{
    /// <summary>版本号展示文本。</summary>
    public string DisplayVersion => Version;

    /// <summary>是否为当前版本。</summary>
    public string CurrentLabel => IsCurrent ? "当前版本" : string.Empty;

    /// <summary>变更条目总数。</summary>
    public int ChangeCount => Sections.Sum(x => x.Items.Count);

    /// <summary>是否有内容。</summary>
    public bool HasContent => ChangeCount > 0;
}