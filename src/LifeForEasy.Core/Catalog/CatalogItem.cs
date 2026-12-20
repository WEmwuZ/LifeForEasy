using LifeForEasy.Core.Elevation;

namespace LifeForEasy.Core.Catalog;

/// <summary>软件导航条目的来源类型。</summary>
public enum CatalogSourceKind
{
    /// <summary>微软商店有该应用，跳转 PDP。</summary>
    MicrosoftStore = 0,

    /// <summary>商店没有，跳转官方网站下载页。</summary>
    OfficialWebsite = 1,

    /// <summary>仅提供 winget 命令文本供用户复制，应用不执行。</summary>
    WingetCommand = 2,
}

/// <summary>
/// 软件目录条目。本产品只做导航，不托管、不分发、不静默安装任何
/// 第三方软件。
/// </summary>
public sealed record CatalogItem(
    string Id,
    string Name,
    string Category,
    string Publisher,
    CatalogSourceKind SourceKind,
    string? StoreProductId = null,
    string? OfficialUrl = null,
    string? WingetId = null,
    string? LicenseNote = null,
    string? Description = null)
{
    /// <summary>生成商店 PDP 深链接。ProductId 缺失时返回 null。</summary>
    public string? BuildStoreUri()
        => string.IsNullOrWhiteSpace(StoreProductId)
            ? null
            : $"ms-windows-store://pdp/?ProductId={StoreProductId}";

    /// <summary>生成商店网页兜底链接。</summary>
    public string? BuildStoreWebUri()
        => string.IsNullOrWhiteSpace(StoreProductId)
            ? null
            : $"https://apps.microsoft.com/detail/{StoreProductId}";

    /// <summary>
    /// 生成供用户复制的 winget 命令文本。
    /// 应用只提供文本，不会自动执行。
    /// </summary>
    public string? BuildWingetCommandText()
        => string.IsNullOrWhiteSpace(WingetId)
            ? null
            : $"winget install --id {WingetId} -e";

    /// <summary>主操作应打开的链接：商店条目优先 PDP，其余用官网。</summary>
    public string? PrimaryUrl => SourceKind == CatalogSourceKind.MicrosoftStore
        ? BuildStoreUri() ?? BuildStoreWebUri()
        : OfficialUrl;
}

// ────────────────────────────────────────────────────────────
// 软件导航打开策略（纯逻辑，不启动任何进程、不访问系统状态）。
// 放在 Core 中便于单元测试；WinUI 的 SystemUriLauncher 与
// CatalogViewModel 只负责把这里的判定接到真实的系统外壳和 UI 状态。
// ────────────────────────────────────────────────────────────

/// <summary>软件导航链接的协议类别。</summary>
public enum CatalogUriClass
{
    /// <summary>缺失或不在白名单内。</summary>
    Invalid = 0,

    /// <summary>普通网页链接（http / https）。</summary>
    Web = 1,

    /// <summary>微软商店深链接（ms-windows-store）。</summary>
    Store = 2,
}

/// <summary>链接白名单校验、协议分类与商店网页回退规则。</summary>
public static class CatalogUriPolicy
{
    /// <summary>Microsoft Store 协议名。</summary>
    public const string StoreScheme = "ms-windows-store";

    /// <summary>
    /// 校验只允许 http、https、ms-windows-store 的绝对链接，拒绝控制字符、空白、
    /// 引号与可能干扰命令行解析的字符。正常目录链接（含百分号编码）不会命中。
    /// </summary>
    public static bool TryParse(string? rawUrl, out Uri uri, out CatalogUriClass uriClass)
    {
        uri = null!;
        uriClass = CatalogUriClass.Invalid;
        if (string.IsNullOrWhiteSpace(rawUrl))
        {
            return false;
        }

        var candidate = rawUrl.Trim();
        foreach (var ch in candidate)
        {
            if (char.IsControl(ch) || char.IsWhiteSpace(ch)
                || ch is '"' or '\'' or '\\' or '<' or '>' or '`' or '|')
            {
                return false;
            }
        }

        if (!Uri.TryCreate(candidate, UriKind.Absolute, out var parsed))
        {
            return false;
        }

        var isWeb = parsed.Scheme.Equals(Uri.UriSchemeHttp, StringComparison.OrdinalIgnoreCase)
            || parsed.Scheme.Equals(Uri.UriSchemeHttps, StringComparison.OrdinalIgnoreCase);
        var isStore = parsed.Scheme.Equals(StoreScheme, StringComparison.OrdinalIgnoreCase);
        if ((!isWeb && !isStore) || string.IsNullOrEmpty(parsed.Host))
        {
            return false;
        }

        uri = parsed;
        uriClass = isStore ? CatalogUriClass.Store : CatalogUriClass.Web;
        return true;
    }

    /// <summary>
    /// 只有商店深链接才允许回退到商店网页；回退地址必须是白名单内的 https 链接。
    /// 普通网页链接永远拿不到回退地址，避免被改写成商店地址。
    /// </summary>
    public static bool TryGetStoreWebFallback(
        CatalogUriClass primaryClass,
        string? storeWebFallbackUrl,
        out Uri fallbackUri)
    {
        fallbackUri = null!;
        if (primaryClass != CatalogUriClass.Store)
        {
            return false;
        }

        if (!TryParse(storeWebFallbackUrl, out var parsed, out var fallbackClass)
            || fallbackClass != CatalogUriClass.Web
            || !parsed.Scheme.Equals(Uri.UriSchemeHttps, StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        fallbackUri = parsed;
        return true;
    }
}

/// <summary>纯逻辑的一次启动路线，与 WinUI 的 SystemUriLaunchMethod 一一对应。</summary>
public enum CatalogLaunchRoute
{
    /// <summary>没有发出请求。</summary>
    None = 0,

    /// <summary>当前进程直接 ShellExecute。</summary>
    ShellExecute = 1,

    /// <summary>
    /// 经 explorer.exe（桌面 shell）发起。
    /// A0.016-fix2 起不再作为默认路线的组成部分：实测 explorer.exe 收到 ms-windows-store://
    /// 参数时会打开“文档”文件夹而不是商店；对 https 也可能由提权 explorer 拉起提升的 Edge。
    /// 保留枚举值仅为兼容既有数据/诊断文案。
    /// </summary>
    Explorer = 2,

    /// <summary>商店深链失败后打开商店网页。</summary>
    StoreWebFallback = 3,

    /// <summary>
    /// 提权态下使用当前登录会话的普通权限关联令牌（TokenLinkedToken）启动系统协议处理器，
    /// 由普通权限进程发起 ShellExecute：浏览器/商店以普通用户身份激活，不继承管理员令牌。
    /// </summary>
    NormalUserShell = 4,
}

/// <summary>打开链接失败的内部原因分类；界面只显示由它映射出的固定文案。</summary>
public enum CatalogLaunchFailureKind
{
    None = 0,
    LaunchFailed = 1,
    InvalidUri = 2,
    HandlerNotFound = 3,
    NoAssociation = 4,
    Cancelled = 5,
    ElevatedBrowserConflict = 6,
    ElevatedShellUnavailable = 7,
    ElevationRequired = 8,
    AccessDenied = 9,
}

/// <summary>
/// 路由与失败判定（A0.016-fix2 起基于实机行为重新确定）：
///   - 普通态（非提权进程）：直接以本进程 ShellExecute 发起，不再以“探测到提升 Edge 实例”为由
///     绕到 explorer.exe，也不再把 explorer 当作商店协议的兜底——
///     实机验证 explorer.exe 收到 ms-windows-store:// 参数会打开“文档”文件夹而不是商店；
///     https 经 explorer 发起同样可能落到提升的 Edge 实例上，触发“现有实例正在以提升的权限运行”提示；
///   - 提权态：统一经普通用户权限的关联令牌（TokenLinkedToken）启动系统协议处理器，
///     由普通权限进程发起 ShellExecute，浏览器/商店都不继承管理员令牌；
///     不直接由提权进程 ShellExecute，也不使用 explorer.exe 转交；
///   - 商店深链全部失败后才回退到商店网页（https://apps.microsoft.com/detail/...），走普通网页路线。
///   - hasElevatedEdge / elevatedEdgeRouteFailed 仅为兼容旧调用方保留，不再影响路由：
///     是否存在提升的 Edge 实例只用于界面上的冲突提示（该提示由 SystemUriLauncher 的
///     ElevatedEdgeConflict 标记带回）。
/// </summary>
public static class CatalogLaunchPolicy
{
    /// <summary>按当前环境和协议类别给出有序的候选路线（不含商店网页回退）。</summary>
    public static IReadOnlyList<CatalogLaunchRoute> BuildRoutes(
        CatalogUriClass uriClass,
        bool currentProcessElevated,
        bool hasElevatedEdge,
        bool elevatedEdgeRouteFailed = false)
    {
        if (uriClass == CatalogUriClass.Invalid)
        {
            return Array.Empty<CatalogLaunchRoute>();
        }

        if (currentProcessElevated)
        {
            // 提权态：经普通用户关联令牌发起（见上）。
            return new[] { CatalogLaunchRoute.NormalUserShell };
        }

        // 普通态：直接 ShellExecute（https / ms-windows-store 均由系统外壳以当前普通令牌处理）。
        return new[] { CatalogLaunchRoute.ShellExecute };
    }

    /// <summary>当前环境下是否允许由本进程直接 ShellExecute 目标链接。</summary>
    public static bool IsShellExecuteAllowed(
        CatalogUriClass uriClass,
        bool currentProcessElevated,
        bool hasElevatedEdge)
        => uriClass != CatalogUriClass.Invalid && !currentProcessElevated;

    /// <summary>
    /// 只有权限 / 提权冲突相关的原因才提供“申请权限并重试”入口。
    /// 无关联（1155）、找不到程序（2）、用户取消（1223）或其他普通启动失败都只给手动访问地址。
    /// </summary>
    public static bool RequiresPermissionRetry(CatalogLaunchFailureKind kind)
        => kind is CatalogLaunchFailureKind.AccessDenied
            or CatalogLaunchFailureKind.ElevationRequired
            or CatalogLaunchFailureKind.ElevatedBrowserConflict
            or CatalogLaunchFailureKind.ElevatedShellUnavailable;

    /// <summary>把 Win32 错误码映射为内部原因分类。</summary>
    public static CatalogLaunchFailureKind ClassifyNativeError(int nativeErrorCode) => nativeErrorCode switch
    {
        5 => CatalogLaunchFailureKind.AccessDenied,          // ERROR_ACCESS_DENIED
        740 => CatalogLaunchFailureKind.ElevationRequired,   // ERROR_ELEVATION_REQUIRED
        1155 => CatalogLaunchFailureKind.NoAssociation,      // ERROR_NO_ASSOCIATION
        2 => CatalogLaunchFailureKind.HandlerNotFound,       // ERROR_FILE_NOT_FOUND
        1223 => CatalogLaunchFailureKind.Cancelled,          // ERROR_CANCELLED
        _ => CatalogLaunchFailureKind.LaunchFailed,
    };

    /// <summary>合并多条路线的失败原因：权限相关原因优先保留，避免被兜底路线的通用失败覆盖。</summary>
    public static CatalogLaunchFailureKind MergeFailureKinds(
        CatalogLaunchFailureKind first,
        CatalogLaunchFailureKind second)
        => Rank(first) >= Rank(second) ? first : second;

    /// <summary>固定的可读失败原因文案（不包含任何底层异常文本）。</summary>
    public static string DescribeFailure(CatalogLaunchFailureKind kind) => kind switch
    {
        CatalogLaunchFailureKind.InvalidUri => "链接缺失或协议不在允许范围内",
        CatalogLaunchFailureKind.NoAssociation => "系统没有关联可打开该链接的程序",
        CatalogLaunchFailureKind.HandlerNotFound => "找不到可用的启动程序",
        CatalogLaunchFailureKind.Cancelled => "操作被系统取消",
        CatalogLaunchFailureKind.AccessDenied => "系统拒绝访问",
        CatalogLaunchFailureKind.ElevationRequired => "该操作需要更高权限",
        CatalogLaunchFailureKind.ElevatedBrowserConflict => "检测到已有以提升权限运行的 Microsoft Edge 实例",
        CatalogLaunchFailureKind.ElevatedShellUnavailable => "当前以管理员身份运行，未能经普通权限桌面打开",
        _ => "系统未能启动默认浏览器或商店",
    };

    private static int Rank(CatalogLaunchFailureKind kind) => kind switch
    {
        CatalogLaunchFailureKind.None => 0,
        CatalogLaunchFailureKind.LaunchFailed => 1,
        CatalogLaunchFailureKind.HandlerNotFound => 2,
        CatalogLaunchFailureKind.InvalidUri => 3,
        CatalogLaunchFailureKind.NoAssociation => 4,
        CatalogLaunchFailureKind.Cancelled => 5,
        CatalogLaunchFailureKind.ElevatedBrowserConflict => 6,
        CatalogLaunchFailureKind.ElevatedShellUnavailable => 7,
        CatalogLaunchFailureKind.ElevationRequired => 8,
        CatalogLaunchFailureKind.AccessDenied => 9,
        _ => 1,
    };
}

/// <summary>待重试的原操作：保存当时条目的链接与名称，不依赖列表实例或当前筛选。</summary>
public sealed record CatalogRetryTarget(
    string ItemId,
    string Name,
    string PrimaryUrl,
    string? StoreWebFallbackUrl,
    bool IsStoreItem)
{
    /// <summary>从目录条目生成重试目标。</summary>
    public static CatalogRetryTarget From(CatalogItem item)
    {
        ArgumentNullException.ThrowIfNull(item);
        var isStore = item.SourceKind == CatalogSourceKind.MicrosoftStore;
        return new CatalogRetryTarget(
            item.Id,
            item.Name,
            item.PrimaryUrl ?? string.Empty,
            isStore ? item.BuildStoreWebUri() : null,
            isStore);
    }
}

/// <summary>一次打开尝试的纯数据结果（由 WinUI 启动器适配得到）。</summary>
/// <param name="Succeeded">是否已把请求交给系统外壳。</param>
/// <param name="Route">实际生效的路线。</param>
/// <param name="TargetUrl">成功时最终打开的地址；失败时建议手动访问的地址。</param>
/// <param name="FailureKind">失败原因分类；成功时为 None。</param>
/// <param name="ElevatedEdgeConflict">普通态网页请求遇到已提升 Edge 实例（可能被其阻止）。</param>
public sealed record CatalogLaunchAttempt(
    bool Succeeded,
    CatalogLaunchRoute Route,
    string TargetUrl,
    CatalogLaunchFailureKind FailureKind = CatalogLaunchFailureKind.None,
    bool ElevatedEdgeConflict = false);

/// <summary>UAC 授权确认的结果分类，由调用方从提权响应映射而来。</summary>
public enum CatalogPermissionGrant
{
    /// <summary>用户已确认管理员权限请求（或当前已经是管理员）。</summary>
    Granted = 0,

    /// <summary>用户在 UAC 提示上取消。</summary>
    Cancelled = 1,

    /// <summary>提权助手不可用。</summary>
    Unavailable = 2,

    /// <summary>其它授权失败。</summary>
    Failed = 3,
}

/// <summary>把提权助手的响应映射为界面可用的授权结果分类（只读，不触发任何系统操作）。</summary>
public static class CatalogPermissionOutcome
{
    public static CatalogPermissionGrant FromResponse(ElevatedResponse? response)
    {
        if (response is null)
        {
            return CatalogPermissionGrant.Failed;
        }

        if (response.Success)
        {
            return CatalogPermissionGrant.Granted;
        }

        var error = response.Error ?? string.Empty;
        if (error.Contains("取消", StringComparison.Ordinal))
        {
            return CatalogPermissionGrant.Cancelled;
        }

        if (error.Contains("助手不存在", StringComparison.Ordinal)
            || error.Contains("助手缺失", StringComparison.Ordinal))
        {
            return CatalogPermissionGrant.Unavailable;
        }

        return CatalogPermissionGrant.Failed;
    }

    /// <summary>
    /// 该提权失败是否为「用户未完成 UAC 确认」类：取消、超时、未返回结果。
    /// 这类失败说明权限确认没有真正完成（而不是系统拒绝授权），
    /// 状态机不应把它当作需要再次弹 UAC 的失败反复提示——用户可以直接重试原链接。
    /// </summary>
    public static bool IsUnconfirmedFailure(ElevatedResponse? response)
    {
        if (response is not null && response.Success)
        {
            return false;
        }

        var error = response?.Error ?? string.Empty;
        return error.Contains("取消", StringComparison.Ordinal)
               || error.Contains("超时", StringComparison.Ordinal)
               || error.Contains("未确认 UAC", StringComparison.Ordinal)
               || error.Contains("未返回结果", StringComparison.Ordinal);
    }
}

/// <summary>
/// 软件导航的打开 / 权限重试状态机（纯逻辑，不弹 UAC、不启动浏览器）。
///
/// 流程：打开 → 权限相关失败（或检测到提升 Edge 实例）→ 保存原操作 → 申请权限确认 →
/// 授权成功后仍回到主进程用普通方式重试原链接；取消或失败保留待重试项，可再次触发。
/// 状态机不重建列表、不修改当前分类；分类筛选与滚动位置由页面实例保持不变。
/// </summary>
public sealed class CatalogNavigationCoordinator
{
    private const string PermissionRetryText = "申请权限并重试";
    private const string NormalDesktopRetryText = "以普通方式重试";
    private const string AuthorizingText = "正在申请权限…";

    private readonly Func<CatalogRetryTarget, CatalogLaunchAttempt> _open;
    private readonly Func<Task<CatalogPermissionGrant>> _requestPermission;
    private readonly Func<bool> _isAlreadyElevated;
    private CatalogRetryTarget? _pending;
    private CatalogLaunchFailureKind _pendingReason = CatalogLaunchFailureKind.None;
    private string _permissionPromptText = string.Empty;
    private string _statusText = string.Empty;
    private bool _isAuthorizing;

    /// <summary>
    /// 最近一次授权确认的原始响应（用于识别“未确认”类失败：取消 / 超时 / 未返回结果）。
    /// A0.016-fix：未确认失败后不再反复弹 UAC，重试直接走普通桌面路径。
    /// </summary>
    private ElevatedResponse? _lastGrantResponse;

    /// <summary>
    /// 兼容既有授权委托（只返回授权分类）：无法拿到原始响应时按分类合成一个最小响应，
    /// 供 <see cref="CatalogPermissionOutcome.IsUnconfirmedFailure"/> 判断。
    /// A0.016-fix：authorize 操作的真实失败（超时 / 未返回结果 / 其它异常）都属于
    /// 「权限确认未完成」而非「系统拒绝授权」——合成响应携带"超时/未确认 UAC"关键词，
    /// 让 <see cref="IsUnconfirmedFailure"/> 能识别，避免重复弹 UAC。
    /// </summary>
    private async Task<ElevatedResponse?> _requestPermissionWithResponse()
    {
        var grant = await _requestPermission().ConfigureAwait(true);
        return grant switch
        {
            CatalogPermissionGrant.Granted => ElevatedResponse.Ok([]),
            CatalogPermissionGrant.Cancelled => ElevatedResponse.Fail("用户取消了提权请求"),
            CatalogPermissionGrant.Unavailable => ElevatedResponse.Fail("提权助手不存在，权限确认未完成（未确认 UAC）"),
            _ => ElevatedResponse.Fail("提权进程超时（可能用户未确认 UAC）"),
        };
    }

    public CatalogNavigationCoordinator(
        Func<CatalogRetryTarget, CatalogLaunchAttempt> open,
        Func<Task<CatalogPermissionGrant>> requestPermission,
        Func<bool>? isAlreadyElevated = null)
    {
        _open = open ?? throw new ArgumentNullException(nameof(open));
        _requestPermission = requestPermission ?? throw new ArgumentNullException(nameof(requestPermission));
        _isAlreadyElevated = isAlreadyElevated ?? (static () => false);
    }

    /// <summary>状态变化通知。由 UI 调用方负责封送到 UI 线程。</summary>
    public event Action? Changed;

    /// <summary>待重试的原操作；没有时为 null。</summary>
    public CatalogRetryTarget? PendingTarget => _pending;

    /// <summary>是否显示权限 / 重试提示区域（包括授权进行中）。</summary>
    public bool HasPendingPermissionRetry => _pending is not null;

    /// <summary>重试按钮是否可用（授权进行中禁用，防止重复弹 UAC）。</summary>
    public bool CanRequestPermissionRetry => _pending is not null && !_isAuthorizing;

    /// <summary>是否正在等待权限确认。</summary>
    public bool IsAuthorizing => _isAuthorizing;

    /// <summary>权限或提权冲突提示文案。</summary>
    public string PermissionPromptText => _permissionPromptText;

    /// <summary>重试按钮文案。</summary>
    public string RetryActionText
    {
        get
        {
            if (_isAuthorizing)
            {
                return AuthorizingText;
            }

            return _pendingReason == CatalogLaunchFailureKind.ElevatedShellUnavailable || _isAlreadyElevated()
                ? NormalDesktopRetryText
                : PermissionRetryText;
        }
    }

    /// <summary>底部操作反馈文本。</summary>
    public string StatusText => _statusText;

    /// <summary>执行一次打开。所有失败都转为状态文本，不向调用方抛异常。</summary>
    public void Open(CatalogRetryTarget target)
    {
        ArgumentNullException.ThrowIfNull(target);

        if (_isAuthorizing)
        {
            _statusText = "正在申请权限，请先完成当前的系统确认。";
            NotifyChanged();
            return;
        }

        ApplyAttempt(target, ExecuteOpen(target), retriedAfterGrant: false);
    }

    /// <summary>
    /// 申请权限确认并在成功后重试原操作。授权只用于确认用户意图；
    /// 重试仍由 <c>open</c> 委托走普通桌面路径，不在提权助手里打开浏览器。
    /// A0.016-fix：成功打开后清空“未确认授权”记忆，下次权限类失败重新按需申请。
    /// </summary>
    public async Task RequestPermissionAndRetryAsync()
    {
        if (_isAuthorizing)
        {
            return;
        }

        var target = _pending;
        if (target is null)
        {
            return;
        }

        _isAuthorizing = true;
        // 当前已是管理员（或委托普通桌面失败）时再弹 UAC 没有意义：直接重新经普通桌面发起请求。
        // A0.016-fix：上一次授权已经“未确认”过（用户取消过 / 超时）时不再反复弹 UAC——
        // 重复确认不是打开链接的必要条件（授权只是意图确认），直接回到普通桌面路径重试。
        var unconfirmedBefore = CatalogPermissionOutcome.IsUnconfirmedFailure(_lastGrantResponse)
            || _pendingReason == CatalogLaunchFailureKind.ElevatedShellUnavailable;
        var needsGrant = !unconfirmedBefore && !_isAlreadyElevated();
        _statusText = needsGrant
            ? "正在申请管理员权限确认，请在 Windows 提示中选择“是”或“否”…"
            : "正在通过普通权限的桌面方式重试原链接…";
        NotifyChanged();

        if (needsGrant)
        {
            CatalogPermissionGrant grant;
            ElevatedResponse? grantResponse = null;
            try
            {
                grantResponse = await _requestPermissionWithResponse().ConfigureAwait(true);
                grant = CatalogPermissionOutcome.FromResponse(grantResponse);
            }
            catch (Exception)
            {
                grant = CatalogPermissionGrant.Failed;
            }

            _lastGrantResponse = grantResponse;

            if (grant != CatalogPermissionGrant.Granted)
            {
                _isAuthorizing = false;
                var manualUrl = target.PrimaryUrl;
                _statusText = grant switch
                {
                    CatalogPermissionGrant.Cancelled =>
                        $"已取消权限申请。「{target.Name}」尚未打开，可再次点击「{RetryActionText}」或手动访问：{manualUrl}",
                    CatalogPermissionGrant.Unavailable =>
                        $"权限助手不可用，未完成权限申请；请手动访问：{manualUrl}",
                    _ =>
                        $"权限申请未完成，未打开「{target.Name}」；可再次点击「{RetryActionText}」重试（将直接打开，不再重复申请权限），或手动访问：{manualUrl}",
                };
                NotifyChanged();
                return;
            }
        }

        // 授权确认完成后回到主进程重试同一个保存的目标；不在提权上下文中打开任何链接。
        var retry = ExecuteOpen(target);
        _isAuthorizing = false;
        if (retry.Succeeded)
        {
            // 成功后清空未确认记忆：下次权限类失败重新按需申请权限确认。
            _lastGrantResponse = null;
        }

        ApplyAttempt(target, retry, retriedAfterGrant: needsGrant);
    }

    /// <summary>记录与打开无关的反馈（例如复制 winget 命令），不改变待重试项。</summary>
    public void ReportStatus(string message)
    {
        _statusText = message ?? string.Empty;
        NotifyChanged();
    }

    private CatalogLaunchAttempt ExecuteOpen(CatalogRetryTarget target)
    {
        try
        {
            return _open(target);
        }
        catch (Exception)
        {
            return new CatalogLaunchAttempt(
                false,
                CatalogLaunchRoute.None,
                target.PrimaryUrl,
                CatalogLaunchFailureKind.LaunchFailed);
        }
    }

    private void ApplyAttempt(CatalogRetryTarget target, CatalogLaunchAttempt attempt, bool retriedAfterGrant)
    {
        var manualUrl = string.IsNullOrWhiteSpace(attempt.TargetUrl) ? target.PrimaryUrl : attempt.TargetUrl;
        var hasManualUrl = !string.IsNullOrWhiteSpace(manualUrl);
        var grantedPrefix = retriedAfterGrant ? "已获得权限确认，" : string.Empty;

        if (attempt.Succeeded)
        {
            if (attempt.ElevatedEdgeConflict)
            {
                // 请求已交给普通桌面外壳，但提升 Edge 实例可能仍会阻止它：保留重试入口并如实说明。
                Arm(target, CatalogLaunchFailureKind.ElevatedBrowserConflict);
                _statusText = retriedAfterGrant
                    ? $"已再次通过普通桌面方式请求打开：{target.Name}。检测到已有以提升权限运行的 Microsoft Edge 实例，浏览器仍可能无法打开；可稍后重试，或先关闭该 Edge 实例后手动访问：{manualUrl}"
                    : $"已通过普通桌面方式请求打开：{target.Name}。检测到已有以提升权限运行的 Microsoft Edge 实例，浏览器仍可能提示权限冲突；可点击「{RetryActionText}」再次经普通桌面重试，或先关闭该 Edge 实例后手动访问：{manualUrl}";
            }
            else
            {
                ClearPending();
                _statusText = attempt.Route == CatalogLaunchRoute.StoreWebFallback
                    ? (retriedAfterGrant
                        ? $"已获得权限确认，并改用商店网页打开：{target.Name}"
                        : $"商店链接打开失败，已改为打开商店网页：{target.Name}")
                    : $"{grantedPrefix}已打开：{target.Name}";
            }

            NotifyChanged();
            return;
        }

        if (CatalogLaunchPolicy.RequiresPermissionRetry(attempt.FailureKind))
        {
            Arm(target, attempt.FailureKind);
            var reason = CatalogLaunchPolicy.DescribeFailure(attempt.FailureKind);
            _statusText = retriedAfterGrant
                ? $"重试仍未打开：{target.Name}（{reason}）。可再次点击「{RetryActionText}」，或手动访问：{manualUrl}"
                : $"未能打开：{target.Name}（{reason}）。可点击「{RetryActionText}」，或手动访问：{manualUrl}";
            NotifyChanged();
            return;
        }

        ClearPending();
        _statusText = hasManualUrl
            ? $"无法打开默认浏览器或微软商店（{CatalogLaunchPolicy.DescribeFailure(attempt.FailureKind)}），请手动访问：{manualUrl}"
            : $"无法打开：{target.Name} 缺少可用链接或链接不在允许范围内";
        NotifyChanged();
    }

    private void Arm(CatalogRetryTarget target, CatalogLaunchFailureKind reason)
    {
        _pending = target;
        _pendingReason = reason;
        _permissionPromptText = BuildPrompt(target, reason);
    }

    private void ClearPending()
    {
        _pending = null;
        _pendingReason = CatalogLaunchFailureKind.None;
        _permissionPromptText = string.Empty;
    }

    private string BuildPrompt(CatalogRetryTarget target, CatalogLaunchFailureKind reason)
    {
        var button = $"「{RetryActionText}」";
        var alreadyElevated = _isAlreadyElevated();

        if (reason == CatalogLaunchFailureKind.ElevatedShellUnavailable || alreadyElevated)
        {
            return reason switch
            {
                CatalogLaunchFailureKind.ElevatedShellUnavailable =>
                    $"当前应用以管理员身份运行，未能把「{target.Name}」的打开请求交给普通权限的桌面外壳。点击{button}将重新经 explorer.exe 发起请求，不会由管理员进程直接启动浏览器。",
                CatalogLaunchFailureKind.ElevatedBrowserConflict =>
                    $"当前应用以管理员身份运行，并检测到已有以提升权限运行的 Microsoft Edge 实例，可能阻止普通浏览器打开「{target.Name}」。点击{button}将只经 explorer.exe 交回普通桌面处理，不会由管理员进程直接启动浏览器；若该 Edge 实例仍占用默认浏览器，请先关闭它以管理员身份运行的窗口后再试。",
                _ =>
                    $"Windows 拒绝以当前权限打开「{target.Name}」。当前应用已是管理员身份，点击{button}将重新经 explorer.exe 交回普通权限的桌面外壳处理原链接，不会由管理员进程直接启动浏览器。",
            };
        }

        return reason switch
        {
            CatalogLaunchFailureKind.ElevatedBrowserConflict =>
                $"检测到已有以提升权限运行的 Microsoft Edge 实例，可能阻止普通浏览器打开「{target.Name}」。点击{button}，完成权限确认后将通过普通权限的桌面外壳重试原链接；若该 Edge 实例仍占用默认浏览器，请先关闭以管理员身份运行的 Edge 后重试。",
            CatalogLaunchFailureKind.AccessDenied or CatalogLaunchFailureKind.ElevationRequired =>
                $"Windows 拒绝以当前权限打开「{target.Name}」。点击{button}，在 Windows 提示中确认后将继续打开原链接；授权完成后仍由普通权限的桌面外壳发起，不会由管理员进程直接启动浏览器。",
            _ =>
                $"打开「{target.Name}」需要进一步确认权限。点击{button}后将通过普通权限的桌面外壳重试原链接。",
        };
    }

    private void NotifyChanged() => Changed?.Invoke();
}
