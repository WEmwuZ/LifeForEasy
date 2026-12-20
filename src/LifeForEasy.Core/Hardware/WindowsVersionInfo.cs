namespace LifeForEasy.Core.Hardware;

/// <summary>
/// 系统版本详细信息。全部从当前系统读取，不写死具体版本号。
/// </summary>
public sealed record WindowsVersionInfo(
    string Build,
    string BuildBranch,
    string DisplayVersion,
    string EditionId,
    string InstallationType,
    bool IsRetailChannel,
    string ChannelLabel,
    string CurrentBuild = "",
    string? Ubr = null,
    string BuildLabEx = "",
    string ProductName = "",
    string InstallDate = "",
    string Architecture = "")
{
    /// <summary>可读的完整版本信息，例如“26H2 · Build 26300.10253 · 分支 ge_release”。</summary>
    public string DisplayText
    {
        get
        {
            var parts = new List<string>();
            if (!string.IsNullOrWhiteSpace(DisplayVersion))
            {
                parts.Add(DisplayVersion);
            }

            if (!string.IsNullOrWhiteSpace(Build))
            {
                parts.Add($"Build {Build}");
            }

            if (!string.IsNullOrWhiteSpace(BuildBranch))
            {
                parts.Add($"分支 {BuildBranch}");
            }

            return string.Join(" · ", parts);
        }
    }
}
