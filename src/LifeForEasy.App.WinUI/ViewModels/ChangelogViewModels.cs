using LifeForEasy.Core.Changelog;

namespace LifeForEasy.App.WinUI.ViewModels;

/// <summary>版本条目的展示模型。</summary>
public sealed class VersionEntryViewModel(VersionEntry entry)
{
    /// <summary>版本号。</summary>
    public string DisplayVersion => entry.DisplayVersion;

    /// <summary>是否为当前版本。</summary>
    public bool IsCurrent => entry.IsCurrent;

    /// <summary>发布日期。</summary>
    public string ReleasedText => string.IsNullOrWhiteSpace(entry.ReleasedAt)
        ? string.Empty
        : entry.ReleasedAt;

    /// <summary>变更分组。</summary>
    public IReadOnlyList<ChangeSectionViewModel> Sections
        => entry.Sections.Select(s => new ChangeSectionViewModel(s)).ToList();
}

/// <summary>变更分组的展示模型。</summary>
public sealed class ChangeSectionViewModel(ChangeSection section)
{
    /// <summary>分组标题。</summary>
    public string Heading => section.Heading;

    /// <summary>该组条目。</summary>
    public IReadOnlyList<ChangeItemViewModel> Items
        => section.Items.Select(i => new ChangeItemViewModel(i, section.Marker)).ToList();
}

/// <summary>单条变更的展示模型。</summary>
public sealed class ChangeItemViewModel(ChangeItem item, string marker)
{
    /// <summary>标记符号（+ 或 -）。</summary>
    public string Marker => marker;

    /// <summary>标题。</summary>
    public string Title => item.Title;

    /// <summary>详细说明。</summary>
    public string Detail => item.Detail;

    /// <summary>是否有详细说明。</summary>
    public bool HasDetail => item.HasDetail;
}