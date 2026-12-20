using System.ComponentModel;
using System.Diagnostics;
using LifeForEasy.Core.Catalog;
using LifeForEasy.Core.Elevation;

namespace LifeForEasy.App.WinUI.Services;

/// <summary>系统链接的打开方式。</summary>
public enum SystemUriLaunchMethod
{
    /// <summary>没有成功打开。</summary>
    None = 0,

    /// <summary>经系统 ShellExecute 打开（默认浏览器 / 商店协议）。</summary>
    ShellExecute = 1,

    /// <summary>经已登录用户桌面的 explorer.exe 打开（A0.016-fix2 起不再使用）。</summary>
    ExplorerFallback = 2,

    /// <summary>商店深链失败后改为打开商店网页。</summary>
    StoreWebFallback = 3,

    /// <summary>提权态下经普通用户关联令牌启动系统协议处理器（A0.016-fix2）。</summary>
    NormalUserShell = 4,
}

/// <summary>一次链接启动尝试的结果。</summary>
/// <param name="Succeeded">是否已发起打开。</param>
/// <param name="TargetUrl">成功时为最终打开的地址；失败时为可手动访问的地址（无可用地址时为空）。</param>
/// <param name="Method">实际生效的打开方式。</param>
/// <param name="FailureReason">固定的可读失败原因，成功时为 null；不包含底层异常文本。</param>
public sealed record SystemUriLaunchResult(
    bool Succeeded,
    string TargetUrl,
    SystemUriLaunchMethod Method,
    string? FailureReason = null)
{
    /// <summary>失败原因分类；成功时为 <see cref="CatalogLaunchFailureKind.None"/>。</summary>
    public CatalogLaunchFailureKind FailureKind { get; init; } = CatalogLaunchFailureKind.None;

    /// <summary>普通态网页请求遇到已提升权限的 Edge 实例（可能被其单实例机制阻止）。</summary>
    public bool ElevatedEdgeConflict { get; init; }
}

/// <summary>
/// 系统 URI 启动器：只负责导航，不下载、不安装，也不执行目录数据里的任何命令。
///
/// 启动策略（路由规则集中在 Core 的 <see cref="CatalogLaunchPolicy"/>，这里只做系统调用）：
///   1. 白名单校验：只允许 http / https / ms-windows-store，拒绝控制字符、空白、引号等；
///   2. 普通权限（非提权进程）：由本进程直接 ShellExecute 发起，https 走默认浏览器、
///      ms-windows-store 走商店协议；不再以探测到提升 Edge 实例为由改走 explorer.exe，
///      也不再把 explorer 当作商店协议的兜底（A0.016-fix2：实测 explorer.exe 收到
///      ms-windows-store:// 参数会打开“文档”文件夹；且对 URL 协议的 ShellExecute 成功时
///      Process.Start 返回 null——这是成功而不是失败，旧代码把它判失败后继续尝试 explorer，
///      造成了“商店打开了又弹错误/文档窗口”的连锁问题）；
///   3. 提权态：经当前登录会话的普通用户关联令牌（TokenLinkedToken）启动系统协议处理器
///      （rundll32 url.dll,FileProtocolHandler &lt;uri&gt;），由普通权限进程 ShellExecute，
///      浏览器/商店都不继承管理员令牌；不再用 explorer.exe 转交；
///   4. 商店深链 ms-windows-store 全部失败后，回退到
///      https://apps.microsoft.com/detail/&lt;ProductId&gt;；普通 URL 绝不走商店 URI，也拿不到商店回退；
///   5. 全部失败时返回固定的可读原因与原因分类而不抛异常：只有访问被拒、需要提升、
///      提升 Edge 冲突才会提供“申请权限并重试”入口；
///      无关联（1155）、找不到程序（2）、用户取消（1223）等普通失败只给手动访问地址。
///
/// 说明：提升的 Edge 单实例机制由 Edge 自身实现，本应用不修改、不终止任何 Edge 进程；
/// 检测只用于在冲突可能发生时如实提示（浏览器可能弹出“现有实例正在以提升的权限运行”）。
/// </summary>
public static class SystemUriLauncher
{
    /// <summary>Microsoft Store 协议名。</summary>
    public const string StoreScheme = CatalogUriPolicy.StoreScheme;

    /// <summary>
    /// 校验并解析可启动的链接。只允许 http、https、ms-windows-store 且必须带主机段。
    /// </summary>
    public static bool TryCreateAllowedUri(string? rawUrl, out Uri uri)
        => CatalogUriPolicy.TryParse(rawUrl, out uri, out _);

    /// <summary>
    /// 尝试用系统方式打开链接。所有异常都在内部转为失败结果，不向外抛出。
    /// </summary>
    /// <param name="rawUrl">主链接，仅允许白名单协议。</param>
    /// <param name="storeWebFallbackUrl">商店网页回退链接（https://apps.microsoft.com/detail/...），只对商店深链生效。</param>
    /// <param name="isElevated">是否管理员权限；null 时通过 <see cref="ElevationDiagnostics"/> 判断。</param>
    /// <param name="hasElevatedEdge">是否检测到提升权限的 Edge 实例；null 时做只读探测。</param>
    public static SystemUriLaunchResult Launch(
        string? rawUrl,
        string? storeWebFallbackUrl = null,
        bool? isElevated = null,
        bool? hasElevatedEdge = null)
    {
        if (!CatalogUriPolicy.TryParse(rawUrl, out var primaryUri, out var primaryClass))
        {
            return new SystemUriLaunchResult(
                false,
                string.Empty,
                SystemUriLaunchMethod.None,
                CatalogLaunchPolicy.DescribeFailure(CatalogLaunchFailureKind.InvalidUri))
            {
                FailureKind = CatalogLaunchFailureKind.InvalidUri,
            };
        }

        var elevated = isElevated ?? ElevationDiagnostics.IsCurrentProcessElevated();

        // 仅在普通态的网页请求上才需要探测提升的 Edge：提权态不再走 explorer，由普通用户令牌发起。
        // 探测结果只用于界面上的冲突提示，不再影响路由。
        var needsEdgeProbe = !elevated && primaryClass == CatalogUriClass.Web;
        var elevatedEdge = needsEdgeProbe && (hasElevatedEdge ?? ElevatedBrowserDetector.HasElevatedEdgeProcess());

        Uri fallbackUri = null!;
        var hasFallback = CatalogUriPolicy.TryGetStoreWebFallback(primaryClass, storeWebFallbackUrl, out fallbackUri);

        var primary = TryOpen(primaryUri, primaryClass, elevated, elevatedEdge, out var primaryMethod, out var primaryKind);
        if (primary)
        {
            // 已交给系统外壳。若探测到提升的 Edge 实例，把冲突标记带出去，
            // 由页面如实提示（浏览器可能弹“现有实例正在以提升的权限运行”）。
            return Succeeded(primaryUri.AbsoluteUri, primaryMethod, elevatedEdge);
        }

        if (hasFallback)
        {
            var fallbackEdge = !elevated && (hasElevatedEdge ?? ElevatedBrowserDetector.HasElevatedEdgeProcess());
            var fallback = TryOpen(fallbackUri, CatalogUriClass.Web, elevated, fallbackEdge, out _, out var fallbackKind);
            var conflict = elevatedEdge || fallbackEdge;

            if (fallback)
            {
                return new SystemUriLaunchResult(
                    true,
                    fallbackUri.AbsoluteUri,
                    SystemUriLaunchMethod.StoreWebFallback)
                {
                    // 回退网页已发起，但提升 Edge 可能阻止它：把冲突原因带出去，由页面提示并保留重试入口。
                    FailureKind = conflict ? CatalogLaunchFailureKind.ElevatedBrowserConflict : CatalogLaunchFailureKind.None,
                    ElevatedEdgeConflict = conflict,
                };
            }

            var mergedFallback = CatalogLaunchPolicy.MergeFailureKinds(primaryKind, fallbackKind);
            if (conflict && !CatalogLaunchPolicy.RequiresPermissionRetry(mergedFallback))
            {
                mergedFallback = CatalogLaunchFailureKind.ElevatedBrowserConflict;
            }

            return Failed(fallbackUri.AbsoluteUri, mergedFallback, conflict);
        }

        return Failed(primaryUri.AbsoluteUri, primaryKind, elevatedEdge || primaryKind == CatalogLaunchFailureKind.ElevatedBrowserConflict);
    }

    private static SystemUriLaunchResult Succeeded(
        string targetUrl,
        SystemUriLaunchMethod method,
        bool elevatedEdgeConflict)
        => new(true, targetUrl, method)
        {
            ElevatedEdgeConflict = elevatedEdgeConflict,
        };

    private static SystemUriLaunchResult Failed(string targetUrl, CatalogLaunchFailureKind kind, bool elevatedEdgeConflict)
        => new(false, targetUrl, SystemUriLaunchMethod.None, CatalogLaunchPolicy.DescribeFailure(kind))
        {
            FailureKind = kind,
            ElevatedEdgeConflict = elevatedEdgeConflict,
        };

    private static bool TryOpen(
        Uri uri,
        CatalogUriClass uriClass,
        bool elevated,
        bool hasElevatedEdge,
        out SystemUriLaunchMethod method,
        out CatalogLaunchFailureKind kind)
    {
        method = SystemUriLaunchMethod.None;
        kind = CatalogLaunchFailureKind.None;

        // 按策略路线发起（普通态：ShellExecute；提权态：普通用户令牌 ShellExecute）。
        var routes = CatalogLaunchPolicy.BuildRoutes(uriClass, elevated, hasElevatedEdge);
        foreach (var route in routes)
        {
            CatalogLaunchFailureKind failure;
            var started = route switch
            {
                CatalogLaunchRoute.ShellExecute => TryStartShell(uri, out failure),
                CatalogLaunchRoute.NormalUserShell => NormalUserShellLauncher.TryOpen(uri, out failure),
                _ => Fail(out failure, CatalogLaunchFailureKind.LaunchFailed),
            };

            if (started)
            {
                method = route == CatalogLaunchRoute.NormalUserShell
                    ? SystemUriLaunchMethod.NormalUserShell
                    : SystemUriLaunchMethod.ShellExecute;
                kind = CatalogLaunchFailureKind.None;
                return true;
            }

            kind = kind == CatalogLaunchFailureKind.None
                ? failure
                : CatalogLaunchPolicy.MergeFailureKinds(kind, failure);
        }

        return false;
    }

    private static bool Fail(out CatalogLaunchFailureKind kind, CatalogLaunchFailureKind value)
    {
        kind = value;
        return false;
    }

    private static bool TryStartShell(Uri uri, out CatalogLaunchFailureKind failure)
    {
        failure = CatalogLaunchFailureKind.None;
        try
        {
            // 直接由当前（非提权）进程走 ShellExecute；不设置 Verb，绝不请求 runas 启动浏览器。
            var startInfo = new ProcessStartInfo(uri.AbsoluteUri)
            {
                UseShellExecute = true,
            };

            using var process = Process.Start(startInfo);

            // 重要（A0.016-fix2）：对 https / ms-windows-store 这类 URI 协议，ShellExecuteEx
            // 成功时往往不会产生新的进程句柄（请求交给已有浏览器实例或由系统外壳激活商店），
            // Process.Start 因此在成功时返回 null。null 是成功而不是失败：
            // 旧代码把 null 判为失败后会继续尝试 explorer.exe 路线，导致商店已被拉起后又去
            // 打开“文档”文件夹（ms-windows-store 参数 explorer 不认识）。
            // 只要 ShellExecuteEx 没有抛异常，就视为已成功交给系统外壳。
            return true;
        }
        catch (Exception ex)
        {
            failure = ClassifyException(ex);
        }

        return false;
    }

    private static CatalogLaunchFailureKind ClassifyException(Exception ex) => ex switch
    {
        OperationCanceledException => CatalogLaunchFailureKind.Cancelled,
        Win32Exception w32 => CatalogLaunchPolicy.ClassifyNativeError(w32.NativeErrorCode),
        _ => CatalogLaunchFailureKind.LaunchFailed,
    };
}
