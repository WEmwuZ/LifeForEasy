using System.Text.Json;
using System.Text.Json.Serialization;

namespace LifeForEasy.Core.Changelog;

/// <summary>
/// 版本历史。内容随版本发布，运行时只读。
///
/// 加载时做严格校验：条目缺字段就跳过并记录原因，
/// 避免界面上出现空白行。
/// </summary>
public sealed class Changelog
{
    private static readonly JsonSerializerOptions Options = new()
    {
        PropertyNameCaseInsensitive = true,
        ReadCommentHandling = JsonCommentHandling.Skip,
        AllowTrailingCommas = true,
    };

    /// <summary>当前应用版本号。</summary>
    public string CurrentVersion { get; private set; } = "Alpha-0.001";

    /// <summary>全部版本，按文件顺序（新版本在前）。</summary>
    public IReadOnlyList<VersionEntry> Versions { get; private set; } = [];

    /// <summary>加载时遇到的问题。</summary>
    public List<string> LoadErrors { get; } = [];

    /// <summary>是否有可展示的版本记录。</summary>
    public bool HasVersions => Versions.Count > 0;

    /// <summary>从 JSON 解析。</summary>
    public Changelog LoadFromJson(string json)
    {
        ChangelogDocument? document;

        try
        {
            document = JsonSerializer.Deserialize<ChangelogDocument>(json, Options);
        }
        catch (JsonException ex)
        {
            LoadErrors.Add($"版本历史解析失败：{ex.Message}");
            return this;
        }

        if (document is null)
        {
            LoadErrors.Add("版本历史内容为空");
            return this;
        }

        if (!string.IsNullOrWhiteSpace(document.CurrentVersion))
        {
            CurrentVersion = document.CurrentVersion.Trim();
        }

        if (document.Versions is null || document.Versions.Count == 0)
        {
            LoadErrors.Add("版本历史中没有版本记录");
            return this;
        }

        var versions = new List<VersionEntry>();

        foreach (var dto in document.Versions)
        {
            var entry = Build(dto);
            if (entry is not null)
            {
                versions.Add(entry);
            }
        }

        Versions = versions;
        return this;
    }

    /// <summary>从文件加载。</summary>
    public Changelog LoadFromFile(string path)
    {
        try
        {
            return LoadFromJson(File.ReadAllText(path));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            LoadErrors.Add($"无法读取版本历史：{ex.Message}");
            return this;
        }
    }

    private VersionEntry? Build(VersionDto dto)
    {
        if (string.IsNullOrWhiteSpace(dto.Version))
        {
            LoadErrors.Add("版本记录缺少版本号");
            return null;
        }

        var sections = new List<ChangeSection>();

        foreach (var sectionDto in dto.Sections ?? [])
        {
            if (!Enum.TryParse<ChangeKind>(sectionDto.Type, ignoreCase: true, out var kind))
            {
                LoadErrors.Add($"{dto.Version} 的变更类型无法识别：{sectionDto.Type}");
                continue;
            }

            var items = new List<ChangeItem>();

            foreach (var itemDto in sectionDto.Items ?? [])
            {
                if (string.IsNullOrWhiteSpace(itemDto.Title))
                {
                    LoadErrors.Add($"{dto.Version} 有变更条目缺少标题");
                    continue;
                }

                items.Add(new ChangeItem(itemDto.Title.Trim(), itemDto.Detail?.Trim() ?? string.Empty));
            }

            if (items.Count > 0)
            {
                sections.Add(new ChangeSection(kind, HeadingOf(kind), items));
            }
        }

        if (sections.Count == 0)
        {
            LoadErrors.Add($"{dto.Version} 没有有效变更条目");
            return null;
        }

        return new VersionEntry(
            dto.Version.Trim(),
            dto.ReleasedAt?.Trim() ?? string.Empty,
            dto.IsCurrent,
            sections);
    }

    private static string HeadingOf(ChangeKind kind) => kind switch
    {
        ChangeKind.Added => "新增",
        ChangeKind.Fixed => "修复",
        ChangeKind.Improved => "改进",
        ChangeKind.Removed => "移除",
        _ => "变更",
    };

    private sealed record ChangelogDocument(
        string? SchemaVersion,
        string? CurrentVersion,
        List<VersionDto>? Versions);

    private sealed record VersionDto(
        string? Version,
        string? ReleasedAt,
        [property: JsonPropertyName("isCurrent")] bool IsCurrent,
        List<SectionDto>? Sections);

    private sealed record SectionDto(
        string? Type,
        List<ItemDto>? Items);

    private sealed record ItemDto(
        string? Title,
        string? Detail);
}