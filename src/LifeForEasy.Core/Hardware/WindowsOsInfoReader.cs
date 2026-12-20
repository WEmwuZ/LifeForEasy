using Microsoft.Win32;

namespace LifeForEasy.Core.Hardware;

/// <summary>
/// 从当前系统注册表读取详细版本号、分支与发布渠道。
/// 全部从 HKLM 实际读取，不写死任何版本号或分支名。
/// </summary>
public static class WindowsOsInfoReader
{
    private const string CurrentVersionPath = @"SOFTWARE\Microsoft\Windows NT\CurrentVersion";
    private const string SelfHostApplicabilityPath = @"SOFTWARE\Microsoft\WindowsSelfHost\Applicability";
    private const string SelfHostUiSelectionPath = @"SOFTWARE\Microsoft\WindowsSelfHost\UI\Selection";

    /// <summary>读取当前系统版本与渠道信息。读取失败时返回 null。</summary>
    public static WindowsVersionInfo? Read(string? osDescription = null)
    {
        try
        {
            using var current = Registry.LocalMachine.OpenSubKey(CurrentVersionPath);
            if (current is null)
            {
                return null;
            }

            var currentBuild = ReadString(current, "CurrentBuild")
                ?? ReadString(current, "CurrentBuildNumber")
                ?? string.Empty;

            // UBR 是修订号（如 26300.9818 中的 9818），必须和 CurrentBuild 组合才是完整 Build。
            var ubr = ReadInt(current, "UBR");
            var build = ubr is > 0 ? $"{currentBuild}.{ubr}" : currentBuild;

            var buildBranch = ReadString(current, "BuildBranch") ?? string.Empty;
            var displayVersion = ReadString(current, "DisplayVersion") ?? string.Empty;
            var editionId = ReadString(current, "EditionID") ?? string.Empty;
            var installationType = ReadString(current, "InstallationType") ?? string.Empty;
            var buildLabEx = ReadString(current, "BuildLabEx") ?? string.Empty;
            var productName = ReadString(current, "ProductName") ?? string.Empty;
            var installDate = ReadInstallDate(current);
            var architecture = ReadArchitecture(current);

            using var applicability = Registry.LocalMachine.OpenSubKey(SelfHostApplicabilityPath);
            using var selection = Registry.LocalMachine.OpenSubKey(SelfHostUiSelectionPath);

            var branchName = ReadString(applicability, "BranchName") ?? ReadString(selection, "UIBranch");
            var ring = ReadString(applicability, "Ring") ?? ReadString(selection, "UIRing");

            var isRetail = IsRetailChannel(buildBranch, branchName, ring, osDescription);
            var label = DescribeChannel(isRetail, buildBranch, branchName, ring);

            return new WindowsVersionInfo(
                build.Trim(),
                buildBranch.Trim(),
                displayVersion.Trim(),
                editionId.Trim(),
                installationType.Trim(),
                isRetail,
                label,
                currentBuild.Trim(),
                ubr?.ToString(System.Globalization.CultureInfo.InvariantCulture),
                buildLabEx.Trim(),
                productName.Trim(),
                installDate,
                architecture);
        }
        catch (Exception ex) when (ex is System.Security.SecurityException or UnauthorizedAccessException or IOException)
        {
            return null;
        }
    }

    /// <summary>
    /// 判断是否为官方 Retail 渠道。以下任一明确信号出现即视为非 Retail：
    ///   1. Insider 分支（Canary / Dev / Beta / Release Preview）；
    ///   2. Insider 环（Ring / UIRing 存在且不是 Retail）；
    ///   3. 构建分支或系统描述带 prerelease 预览字样。
    /// </summary>
    public static bool IsRetailChannel(
        string? buildBranch,
        string? branchName,
        string? ring,
        string? osDescription)
    {
        var branch = branchName?.Trim() ?? string.Empty;
        if (IsInsiderBranch(branch))
        {
            return false;
        }

        var ringValue = ring?.Trim() ?? string.Empty;
        if (ringValue.Length > 0
            && !string.Equals(ringValue, "Retail", StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        if (!string.IsNullOrWhiteSpace(buildBranch)
            && buildBranch.Contains("prerelease", StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        if (!string.IsNullOrWhiteSpace(osDescription)
            && osDescription.Contains("Insider Preview", StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        return true;
    }

    /// <summary>可读的渠道名称。Retail 时返回“Retail 渠道”。</summary>
    public static string DescribeChannel(
        bool isRetail,
        string? buildBranch,
        string? branchName,
        string? ring)
    {
        if (isRetail)
        {
            return "Retail 渠道";
        }

        var branch = branchName?.Trim() ?? string.Empty;
        if (branch.Length > 0)
        {
            return branch switch
            {
                _ when branch.Contains("Canary", StringComparison.OrdinalIgnoreCase) => "Canary 渠道",
                _ when branch.Contains("ReleasePreview", StringComparison.OrdinalIgnoreCase) => "Release Preview 渠道",
                _ when branch.Contains("Beta", StringComparison.OrdinalIgnoreCase) => "Beta 渠道",
                _ when branch.Contains("Dev", StringComparison.OrdinalIgnoreCase) => "Dev 渠道",
                _ => $"非 Retail 渠道（{branch}）",
            };
        }

        var ringValue = ring?.Trim() ?? string.Empty;
        if (ringValue.Length > 0 && !string.Equals(ringValue, "Retail", StringComparison.OrdinalIgnoreCase))
        {
            return $"非 Retail 渠道（Ring：{ringValue}）";
        }

        if (!string.IsNullOrWhiteSpace(buildBranch)
            && buildBranch.Contains("prerelease", StringComparison.OrdinalIgnoreCase))
        {
            return $"预览分支（{buildBranch}）";
        }

        return "非 Retail 渠道";
    }

    private static bool IsInsiderBranch(string branch)
    {
        if (branch.Length == 0)
        {
            return false;
        }

        return branch.Contains("Canary", StringComparison.OrdinalIgnoreCase)
               || branch.Contains("Dev", StringComparison.OrdinalIgnoreCase)
               || branch.Contains("Beta", StringComparison.OrdinalIgnoreCase)
               || branch.Contains("ReleasePreview", StringComparison.OrdinalIgnoreCase)
               || branch.Contains("Insider", StringComparison.OrdinalIgnoreCase);
    }

    private static string? ReadString(RegistryKey? key, string name)
    {
        if (key is null)
        {
            return null;
        }

        try
        {
            return key.GetValue(name) as string;
        }
        catch (Exception ex) when (ex is IOException or System.Security.SecurityException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    private static int? ReadInt(RegistryKey? key, string name)
    {
        if (key is null)
        {
            return null;
        }

        try
        {
            var raw = key.GetValue(name);
            return raw is int value ? value : null;
        }
        catch (Exception ex) when (ex is IOException or System.Security.SecurityException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    /// <summary>InstallDate 是 Unix 时间戳，无法解析时返回空值。</summary>
    private static string ReadInstallDate(RegistryKey current)
    {
        var raw = ReadInt(current, "InstallDate");
        if (raw is not > 0)
        {
            return string.Empty;
        }

        try
        {
            return DateTimeOffset.FromUnixTimeSeconds(raw.Value).ToLocalTime().ToString("yyyy-MM-dd HH:mm:ss");
        }
        catch (Exception ex) when (ex is ArgumentOutOfRangeException or FormatException)
        {
            return string.Empty;
        }
    }

    private static string ReadArchitecture(RegistryKey current)
    {
        try
        {
            return System.Runtime.InteropServices.RuntimeInformation.OSArchitecture.ToString();
        }
        catch (Exception)
        {
            return ReadString(current, "BuildArch") ?? string.Empty;
        }
    }
}
