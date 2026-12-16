using LifeForEasy.Core.Hardware;
using LifeForEasy.Core.Tweaks;

namespace LifeForEasy.Core.Guides;

/// <summary>
/// 一条显卡引导内容。全部跳转官方链接，不分发任何安装包。
/// 内容来源可为作者预置或社区贡献，需标注贡献者与验证日期。
/// </summary>
public sealed record GuideEntry(
    string Id,
    GpuVendor Vendor,
    string Title,
    string Section,
    string Body,
    string OfficialUrl,
    string? SecondaryUrl,
    string Contributor,
    DateOnly VerifiedOn,
    RiskLevel Risk,
    bool IsCommunityContribution = false)
{
    /// <summary>来源标签，UI 必须展示，社区内容需如实标注。</summary>
    public string SourceLabel => IsCommunityContribution ? "社区贡献" : "官方预置";

    /// <summary>验证日期距今超过 180 天时提示内容可能过期。</summary>
    public bool IsStale(DateOnly today) => today.DayNumber - VerifiedOn.DayNumber > 180;

    /// <summary>是否提供第二个官方链接。</summary>
    public bool HasSecondary => !string.IsNullOrWhiteSpace(SecondaryUrl);
}