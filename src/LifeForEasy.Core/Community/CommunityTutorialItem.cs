namespace LifeForEasy.Core.Community;

/// <summary>社区教程骨架支持的三类展示形态。</summary>
public enum CommunityTutorialKind
{
    /// <summary>文本浏览：标题 + 摘要 + 分段正文。</summary>
    Text,

    /// <summary>操作视频：离线占位卡片（封面占位、时长、标题、说明），不携带真实视频。</summary>
    Video,

    /// <summary>效果展示图：程序内生成的占位色块/几何图形，不引用真实图片资源。</summary>
    ShowcaseImage,
}

/// <summary>三类展示形态共用的教程内容模型。</summary>
public sealed record CommunityTutorialItem
{
    /// <summary>稳定标识（预设骨架统一以 preset. 开头）。</summary>
    public required string Id { get; init; }

    /// <summary>条目标题。</summary>
    public required string Title { get; init; }

    /// <summary>一句话摘要。</summary>
    public required string Summary { get; init; }

    /// <summary>展示形态：文本 / 操作视频 / 效果展示图。</summary>
    public required CommunityTutorialKind Kind { get; init; }

    /// <summary>正文或补充说明（纯文本，不使用 WebView / HTML / 富文本脚本）。</summary>
    public required string Body { get; init; }

    /// <summary>视频占位文案（Video 使用，例如“预设视频占位（骨架）”）。</summary>
    public string? VideoPlaceholder { get; init; }

    /// <summary>预设时长文本（Video 使用，例如“00:45（预设）”）。</summary>
    public string? VideoDuration { get; init; }

    /// <summary>封面占位/示意图形说明（Video、ShowcaseImage 使用）。</summary>
    public string? CoverHint { get; init; }

    /// <summary>效果图的无障碍替代文本（ShowcaseImage 使用）。</summary>
    public string? ImageAlt { get; init; }

    /// <summary>占位色块颜色，格式 #AARRGGBB（ShowcaseImage 使用）。</summary>
    public string? PlaceholderColor { get; init; }

    /// <summary>分类（如“文件管理”“系统设置”）。</summary>
    public required string Category { get; init; }

    /// <summary>作者/维护者署名。</summary>
    public required string Author { get; init; }

    /// <summary>最后更新时间。</summary>
    public required DateTimeOffset UpdatedAt { get; init; }

    /// <summary>是否明确为预设示例（骨架阶段固定为 true）。</summary>
    public bool IsPresetExample { get; init; } = true;
}
