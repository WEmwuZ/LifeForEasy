using System.Runtime.InteropServices;
using LifeForEasy.Core.Catalog;

namespace LifeForEasy.App.WinUI.Services;

/// <summary>
/// 以“当前登录会话的普通用户权限”发起系统协议打开（A0.016-fix2）。
///
/// 为什么需要：提权进程（管理员运行）如果自己 ShellExecute 一个 URL 协议，浏览器或商店
/// 会继承管理员令牌；实测提权态下把 ms-windows-store:// 参数交给 explorer.exe 则会打开
/// “文档”文件夹而不是商店。正确做法是用当前提权令牌的关联令牌（TokenLinkedToken，
/// 普通完整性级别），经 CreateProcessWithTokenW 启动系统协议处理器
/// （rundll32 url.dll,FileProtocolHandler &lt;uri&gt;），由普通权限进程 ShellExecute，
/// 浏览器 / 商店以普通用户身份激活，不继承管理员令牌，也不需要用户桌面上的 explorer 配合。
/// </summary>
internal static class NormalUserShellLauncher
{
    private const uint TokenQuery = 0x0008;
    private const uint MaximumAllowed = 0x02000000;
    private const int TokenLinkedTokenClass = 19;
    private const int SecurityImpersonation = 2;
    private const int TokenPrimary = 1;
    private const uint CreateNoWindow = 0x08000000;

    /// <summary>
    /// 尝试以普通用户令牌打开 URI。不抛异常；失败返回分类原因。
    /// </summary>
    public static bool TryOpen(Uri uri, out CatalogLaunchFailureKind failure)
    {
        failure = CatalogLaunchFailureKind.None;
        var currentToken = IntPtr.Zero;
        var linkedToken = IntPtr.Zero;
        var primaryToken = IntPtr.Zero;
        try
        {
            if (!OpenProcessToken(GetCurrentProcess(), TokenQuery, out currentToken))
            {
                failure = ClassifyError(Marshal.GetLastWin32Error());
                return false;
            }

            var linkedSize = IntPtr.Size;
            var linkedBuffer = Marshal.AllocHGlobal(linkedSize);
            try
            {
                if (!GetTokenInformation(currentToken, TokenLinkedTokenClass, linkedBuffer, linkedSize, out _))
                {
                    failure = ClassifyError(Marshal.GetLastWin32Error());
                    return false;
                }

                linkedToken = Marshal.ReadIntPtr(linkedBuffer);
            }
            finally
            {
                Marshal.FreeHGlobal(linkedBuffer);
            }

            if (linkedToken == IntPtr.Zero)
            {
                failure = CatalogLaunchFailureKind.LaunchFailed;
                return false;
            }

            if (!DuplicateTokenEx(linkedToken, MaximumAllowed, IntPtr.Zero,
                    SecurityImpersonation, TokenPrimary, out primaryToken))
            {
                failure = ClassifyError(Marshal.GetLastWin32Error());
                return false;
            }

            var systemDirectory = Environment.GetFolderPath(Environment.SpecialFolder.System);
            var rundll32 = string.IsNullOrEmpty(systemDirectory)
                ? "rundll32.exe"
                : Path.Combine(systemDirectory, "rundll32.exe");
            // FileProtocolHandler 会对传入的 URL 调用 ShellExecute；命令行由我们自己构造，
            // 但 URI 已通过白名单校验（仅 http/https/ms-windows-store，无引号、空白、控制字符）。
            var commandLine = $"\"{rundll32}\" url.dll,FileProtocolHandler \"{uri.AbsoluteUri}\"";

            var startupInfo = new STARTUPINFO { cb = Marshal.SizeOf<STARTUPINFO>() };
            if (!CreateProcessWithTokenW(primaryToken, 0, null, commandLine, CreateNoWindow,
                    IntPtr.Zero, null, ref startupInfo, out var processInformation))
            {
                failure = ClassifyError(Marshal.GetLastWin32Error());
                return false;
            }

            if (processInformation.hThread != IntPtr.Zero)
            {
                CloseHandle(processInformation.hThread);
            }

            if (processInformation.hProcess != IntPtr.Zero)
            {
                CloseHandle(processInformation.hProcess);
            }

            return true;
        }
        catch (Exception)
        {
            failure = CatalogLaunchFailureKind.LaunchFailed;
            return false;
        }
        finally
        {
            if (primaryToken != IntPtr.Zero)
            {
                CloseHandle(primaryToken);
            }

            if (linkedToken != IntPtr.Zero)
            {
                CloseHandle(linkedToken);
            }

            if (currentToken != IntPtr.Zero)
            {
                CloseHandle(currentToken);
            }
        }
    }

    private static CatalogLaunchFailureKind ClassifyError(int error) => error switch
    {
        5 => CatalogLaunchFailureKind.AccessDenied,
        740 => CatalogLaunchFailureKind.ElevationRequired,
        _ => CatalogLaunchFailureKind.LaunchFailed,
    };

    [StructLayout(LayoutKind.Sequential)]
    private struct STARTUPINFO
    {
        public int cb;
        public IntPtr lpReserved;
        public IntPtr lpDesktop;
        public IntPtr lpTitle;
        public int dwX;
        public int dwY;
        public int dwXSize;
        public int dwYSize;
        public int dwXCountChars;
        public int dwYCountChars;
        public int dwFillAttribute;
        public int dwFlags;
        public short wShowWindow;
        public short cbReserved2;
        public IntPtr lpReserved2;
        public IntPtr hStdInput;
        public IntPtr hStdOutput;
        public IntPtr hStdError;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct PROCESS_INFORMATION
    {
        public IntPtr hProcess;
        public IntPtr hThread;
        public int dwProcessId;
        public int dwThreadId;
    }

    [DllImport("kernel32.dll")]
    private static extern IntPtr GetCurrentProcess();

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool CloseHandle(IntPtr hObject);

    [DllImport("advapi32.dll", SetLastError = true)]
    private static extern bool OpenProcessToken(IntPtr processHandle, uint desiredAccess, out IntPtr tokenHandle);

    [DllImport("advapi32.dll", SetLastError = true)]
    private static extern bool GetTokenInformation(
        IntPtr tokenHandle,
        int tokenInformationClass,
        IntPtr tokenInformation,
        int tokenInformationLength,
        out int returnLength);

    [DllImport("advapi32.dll", SetLastError = true)]
    private static extern bool DuplicateTokenEx(
        IntPtr hExistingToken,
        uint dwDesiredAccess,
        IntPtr lpTokenAttributes,
        int impersonationLevel,
        int tokenType,
        out IntPtr phNewToken);

    [DllImport("advapi32.dll", SetLastError = true, CharSet = CharSet.Unicode, ExactSpelling = true)]
    private static extern bool CreateProcessWithTokenW(
        IntPtr hToken,
        uint dwLogonFlags,
        string? lpApplicationName,
        string lpCommandLine,
        uint dwCreationFlags,
        IntPtr lpEnvironment,
        string? lpCurrentDirectory,
        ref STARTUPINFO lpStartupInfo,
        out PROCESS_INFORMATION lpProcessInformation);
}
