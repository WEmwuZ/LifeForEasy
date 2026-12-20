using System.Diagnostics;
using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;

namespace LifeForEasy.App.WinUI.Services;

/// <summary>
/// 只读探测是否存在以提升权限（管理员令牌）运行的 Microsoft Edge 进程。
///
/// 为什么需要：Edge 的单实例机制会把新请求交给已有浏览器进程。当已有 Edge 以管理员
/// 权限运行时，普通权限的打开请求会被它接收并弹出“现有实例正在以提升的权限运行”
/// 提示。本探测只用于让启动器改走桌面 shell、不直接激活默认浏览器，并在界面上
/// 如实说明；本应用不会终止、重启或修改任何 Edge 进程。
///
/// 可靠性说明：
///   - 同用户高完整性的 Edge 进程可用只读的 OpenProcessToken +
///     TokenElevation 判断；无权以 PROCESS_QUERY_LIMITED_INFORMATION 打开的更可能
///     是高完整性 / 其它用户 / 受保护进程，保守地按“可能已提升”处理；
///   - 任何异常都返回“未确认提升”的结果，不让探测失败阻塞普通打开；
///   - 结果只做短时缓存，避免每次点击都枚举进程；缓存失败不写缓存。
/// </summary>
public static class ElevatedBrowserDetector
{
    private const string EdgeProcessName = "msedge";
    private const uint ProcessQueryLimitedInformation = 0x1000;
    private const uint TokenQuery = 0x0008;
    private const int TokenElevationClass = 20;

    private static readonly TimeSpan CacheDuration = TimeSpan.FromMilliseconds(400);
    private static readonly object Gate = new();

    private static bool _hasCachedResult;
    private static bool _cachedValue;
    private static long _cachedAtTicks;

    /// <summary>
    /// 是否存在提升权限的 Edge 进程。只读查询；不终止任何进程；失败时返回 false。
    /// </summary>
    public static bool HasElevatedEdgeProcess()
    {
        lock (Gate)
        {
            var now = Stopwatch.GetTimestamp();
            if (_hasCachedResult && Stopwatch.GetElapsedTime(_cachedAtTicks, now) < CacheDuration)
            {
                return _cachedValue;
            }
        }

        bool result;
        try
        {
            result = Scan();
        }
        catch (Exception)
        {
            result = false;
        }

        lock (Gate)
        {
            _hasCachedResult = true;
            _cachedValue = result;
            _cachedAtTicks = Stopwatch.GetTimestamp();
        }

        return result;
    }

    /// <summary>清空缓存（供诊断或测试隔离使用）。</summary>
    public static void ResetCache()
    {
        lock (Gate)
        {
            _hasCachedResult = false;
            _cachedValue = false;
        }
    }

    private static bool Scan()
    {
        Process[] processes;
        try
        {
            processes = Process.GetProcessesByName(EdgeProcessName);
        }
        catch (Exception)
        {
            return false;
        }

        foreach (var process in processes)
        {
            try
            {
                if (IsProcessElevated(process.Id))
                {
                    return true;
                }
            }
            catch (Exception)
            {
                // 单个进程查询失败不影响其它进程。
            }
            finally
            {
                process.Dispose();
            }
        }

        return false;
    }

    /// <summary>
    /// 只读判断指定 PID 的进程是否以提升权限运行。
    /// 返回 true 表示已确认提升，或该进程属于更高完整性 / 无法查询（保守按提升处理）。
    /// </summary>
    private static bool IsProcessElevated(int processId)
    {
        var handle = OpenProcess(ProcessQueryLimitedInformation, false, processId);
        if (handle.IsInvalid)
        {
            // 普通权限用户对同用户的普通进程有查询权限；查询被拒绝时保守视为可能更高完整性。
            // 进程已退出等情况同样不影响后续判断。
            return Marshal.GetLastWin32Error() == 5; // ERROR_ACCESS_DENIED
        }

        using (handle)
        {
            if (!OpenProcessToken(handle, TokenQuery, out var tokenHandle))
            {
                return Marshal.GetLastWin32Error() == 5;
            }

            using (tokenHandle)
            {
                if (!GetTokenInformation(tokenHandle, TokenElevationClass, out var elevation, sizeof(int), out _))
                {
                    return false;
                }

                return elevation != 0;
            }
        }
    }

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern SafeProcessHandle OpenProcess(uint desiredAccess, bool inheritHandle, int processId);

    [DllImport("advapi32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool OpenProcessToken(SafeProcessHandle processHandle, uint desiredAccess, out SafeProcessHandle tokenHandle);

    [DllImport("advapi32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetTokenInformation(
        SafeProcessHandle tokenHandle,
        int tokenInformationClass,
        out int tokenInformation,
        int tokenInformationLength,
        out int returnLength);
}
