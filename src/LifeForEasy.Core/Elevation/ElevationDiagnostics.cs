using System.Security.Principal;

namespace LifeForEasy.Core.Elevation;

/// <summary>
/// 提权环境的可观测性工具。
///
/// 为什么需要它：提权失败时用户只会看到"没反应"。
/// 把这些事实暴露到界面上，才能区分"没弹 UAC"、
/// "弹了但被取消"、"弹了但助手崩溃"这几种完全不同的情况。
/// </summary>
public static class ElevationDiagnostics
{
    /// <summary>当前进程是否以管理员身份运行。</summary>
    public static bool IsCurrentProcessElevated()
    {
        try
        {
            using var identity = WindowsIdentity.GetCurrent();
            var principal = new WindowsPrincipal(identity);
            return principal.IsInRole(WindowsBuiltInRole.Administrator);
        }
        catch (Exception)
        {
            return false;
        }
    }

    /// <summary>给用户看的环境说明。</summary>
    public static string DescribeEnvironment(bool helperAvailable)
    {
        if (IsCurrentProcessElevated())
        {
            return "当前以管理员身份运行，深度项会直接写入，不会弹 UAC。";
        }

        if (!helperAvailable)
        {
            return "提权助手缺失，深度项不可用。";
        }

        return "当前为普通权限。应用深度项时会弹出 UAC 确认框，请点“是”。";
    }
}