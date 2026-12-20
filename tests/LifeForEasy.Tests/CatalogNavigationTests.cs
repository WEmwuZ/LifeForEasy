using LifeForEasy.Core.Catalog;
using LifeForEasy.Core.Elevation;
using Xunit;

namespace LifeForEasy.Tests;

/// <summary>
/// A0.015 BUG-3 / BUG-4 纯逻辑测试：链接白名单与协议分类、商店网页回退规则、
/// 用户态 / 提权态启动路由、失败原因分类，以及“申请权限并重试”状态机。
/// 全部使用假启动器与假授权器：不启动真实浏览器、不弹 UAC、不修改系统状态。
/// </summary>
public sealed class CatalogNavigationTests
{
    private static CatalogRetryTarget WebTarget(string name = "示例软件")
        => new("demo", name, "https://example.com/download", null, IsStoreItem: false);

    private static CatalogRetryTarget StoreTarget(string name = "示例商店应用")
        => new("store-demo", name, "ms-windows-store://pdp/?ProductId=XP9KHM4BK9FZ7Q",
            "https://apps.microsoft.com/detail/XP9KHM4BK9FZ7Q", IsStoreItem: true);

    // ── 1. 白名单与协议分类 ──────────────────────────────────────────

    [Theory]
    [InlineData("https://example.com/path?x=1", CatalogUriClass.Web)]
    [InlineData("http://example.com", CatalogUriClass.Web)]
    [InlineData("ms-windows-store://pdp/?ProductId=XP9KHM4BK9FZ7Q", CatalogUriClass.Store)]
    [InlineData("MS-WINDOWS-STORE://search?query=code", CatalogUriClass.Store)]
    public void 白名单内的链接应按协议分类(string raw, CatalogUriClass expected)
    {
        Assert.True(CatalogUriPolicy.TryParse(raw, out var uri, out var uriClass));
        Assert.Equal(expected, uriClass);
        Assert.False(string.IsNullOrEmpty(uri.Host));
        Assert.Equal(expected == CatalogUriClass.Store ? "ms-windows-store" : uri.Scheme, uri.Scheme);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("javascript:alert(1)//example.com")]
    [InlineData("file:///C:/Windows/System32/calc.exe")]
    [InlineData("cmd://calc")]
    [InlineData("shell:startup")]
    [InlineData("mailto:a@example.com")]
    [InlineData("https://example.com/\" --flag")]
    [InlineData("https://example.com/a b")]
    [InlineData("https://example.com\\evil")]
    [InlineData("https://example.com/<x>")]
    [InlineData("https://example.com/|whoami")]
    [InlineData("ms-windows-store://")]
    [InlineData("https://")]
    [InlineData("not a url")]
    public void 白名单外的链接或含危险字符的链接应被拒绝(string? raw)
    {
        Assert.False(CatalogUriPolicy.TryParse(raw, out _, out var uriClass));
        Assert.Equal(CatalogUriClass.Invalid, uriClass);
    }

    [Fact]
    public void 百分号编码与正常查询参数应被允许()
    {
        Assert.True(CatalogUriPolicy.TryParse(
            "https://example.com/search?q=a%20b&next=https%3A%2F%2Fexample.org%2F", out _, out var uriClass));
        Assert.Equal(CatalogUriClass.Web, uriClass);
    }

    // ── 2. 商店网页回退规则 ──────────────────────────────────────────

    [Fact]
    public void 商店深链可回退到商店网页()
    {
        Assert.True(CatalogUriPolicy.TryGetStoreWebFallback(
            CatalogUriClass.Store,
            "https://apps.microsoft.com/detail/XP9KHM4BK9FZ7Q",
            out var fallback));
        Assert.Equal("https://apps.microsoft.com/detail/XP9KHM4BK9FZ7Q", fallback.AbsoluteUri);
    }

    [Fact]
    public void 普通网页链接绝不使用商店回退()
    {
        Assert.False(CatalogUriPolicy.TryGetStoreWebFallback(
            CatalogUriClass.Web,
            "https://apps.microsoft.com/detail/XP9KHM4BK9FZ7Q",
            out _));
        Assert.False(CatalogUriPolicy.TryGetStoreWebFallback(
            CatalogUriClass.Invalid,
            "https://apps.microsoft.com/detail/XP9KHM4BK9FZ7Q",
            out _));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("ms-windows-store://pdp/?ProductId=XP9KHM4BK9FZ7Q")]
    [InlineData("http://apps.microsoft.com/detail/XP9KHM4BK9FZ7Q")]
    [InlineData("javascript:alert(1)//apps.microsoft.com")]
    public void 非https或非白名单的商店回退地址应被忽略(string? fallback)
    {
        Assert.False(CatalogUriPolicy.TryGetStoreWebFallback(CatalogUriClass.Store, fallback, out _));
    }

    // ── 3. 用户态 / 提权态启动路由 ───────────────────────────────────

    [Theory]
    [InlineData(CatalogUriClass.Web)]
    [InlineData(CatalogUriClass.Store)]
    public void 管理员进程经普通用户令牌发起_绝不直接ShellExecute也不走explorer(CatalogUriClass uriClass)
    {
        var routes = CatalogLaunchPolicy.BuildRoutes(uriClass, currentProcessElevated: true, hasElevatedEdge: true);

        Assert.Single(routes);
        Assert.Equal(CatalogLaunchRoute.NormalUserShell, routes[0]);
        Assert.DoesNotContain(CatalogLaunchRoute.ShellExecute, routes);
        Assert.DoesNotContain(CatalogLaunchRoute.Explorer, routes);
        Assert.False(CatalogLaunchPolicy.IsShellExecuteAllowed(uriClass, true, false));
    }

    [Theory]
    [InlineData(CatalogUriClass.Web)]
    [InlineData(CatalogUriClass.Store)]
    public void 普通态直接ShellExecute_不再走explorer(CatalogUriClass uriClass)
    {
        var routes = CatalogLaunchPolicy.BuildRoutes(uriClass, currentProcessElevated: false, hasElevatedEdge: false);

        Assert.Equal(new[] { CatalogLaunchRoute.ShellExecute }, routes);
        Assert.True(CatalogLaunchPolicy.IsShellExecuteAllowed(uriClass, false, false));
    }

    [Fact]
    public void 普通态检测到提升Edge实例网页仍直接ShellExecute_仅保留冲突提示()
    {
        var routes = CatalogLaunchPolicy.BuildRoutes(CatalogUriClass.Web, currentProcessElevated: false, hasElevatedEdge: true);

        Assert.Equal(new[] { CatalogLaunchRoute.ShellExecute }, routes);
        Assert.DoesNotContain(CatalogLaunchRoute.Explorer, routes);
        Assert.True(CatalogLaunchPolicy.IsShellExecuteAllowed(CatalogUriClass.Web, false, true));
    }

    [Fact]
    public void 商店协议与网页均只走ShellExecute_不因Edge实例改变路线()
    {
        var storeRoutes = CatalogLaunchPolicy.BuildRoutes(CatalogUriClass.Store, currentProcessElevated: false, hasElevatedEdge: true);
        var fallbackRoutes = CatalogLaunchPolicy.BuildRoutes(CatalogUriClass.Web, currentProcessElevated: false, hasElevatedEdge: true);

        Assert.Equal(new[] { CatalogLaunchRoute.ShellExecute }, storeRoutes);
        Assert.Equal(new[] { CatalogLaunchRoute.ShellExecute }, fallbackRoutes);
    }

    [Fact]
    public void 无效协议没有可用路线()
    {
        Assert.Empty(CatalogLaunchPolicy.BuildRoutes(CatalogUriClass.Invalid, false, false));
        Assert.False(CatalogLaunchPolicy.IsShellExecuteAllowed(CatalogUriClass.Invalid, false, false));
    }

    // ── 4. 失败原因分类与权限重试判定 ─────────────────────────────────

    [Theory]
    [InlineData(5, CatalogLaunchFailureKind.AccessDenied)]
    [InlineData(740, CatalogLaunchFailureKind.ElevationRequired)]
    [InlineData(1155, CatalogLaunchFailureKind.NoAssociation)]
    [InlineData(2, CatalogLaunchFailureKind.HandlerNotFound)]
    [InlineData(1223, CatalogLaunchFailureKind.Cancelled)]
    [InlineData(32, CatalogLaunchFailureKind.LaunchFailed)]
    public void Win32错误码应映射到内部原因分类(int nativeError, CatalogLaunchFailureKind expected)
    {
        Assert.Equal(expected, CatalogLaunchPolicy.ClassifyNativeError(nativeError));
    }

    [Theory]
    [InlineData(CatalogLaunchFailureKind.AccessDenied, true)]
    [InlineData(CatalogLaunchFailureKind.ElevationRequired, true)]
    [InlineData(CatalogLaunchFailureKind.ElevatedBrowserConflict, true)]
    [InlineData(CatalogLaunchFailureKind.ElevatedShellUnavailable, true)]
    [InlineData(CatalogLaunchFailureKind.None, false)]
    [InlineData(CatalogLaunchFailureKind.LaunchFailed, false)]
    [InlineData(CatalogLaunchFailureKind.InvalidUri, false)]
    [InlineData(CatalogLaunchFailureKind.HandlerNotFound, false)]
    [InlineData(CatalogLaunchFailureKind.NoAssociation, false)]
    [InlineData(CatalogLaunchFailureKind.Cancelled, false)]
    public void 只有权限或提权冲突原因才提供一键申请权限入口(CatalogLaunchFailureKind kind, bool expected)
    {
        Assert.Equal(expected, CatalogLaunchPolicy.RequiresPermissionRetry(kind));
    }

    [Fact]
    public void 合并失败原因时权限原因优先保留()
    {
        Assert.Equal(
            CatalogLaunchFailureKind.AccessDenied,
            CatalogLaunchPolicy.MergeFailureKinds(CatalogLaunchFailureKind.LaunchFailed, CatalogLaunchFailureKind.AccessDenied));
        Assert.Equal(
            CatalogLaunchFailureKind.NoAssociation,
            CatalogLaunchPolicy.MergeFailureKinds(CatalogLaunchFailureKind.NoAssociation, CatalogLaunchFailureKind.LaunchFailed));
    }

    [Fact]
    public void 固定文案不含底层异常类型或错误码()
    {
        foreach (var kind in Enum.GetValues<CatalogLaunchFailureKind>())
        {
            var text = CatalogLaunchPolicy.DescribeFailure(kind);
            Assert.False(string.IsNullOrWhiteSpace(text));
            Assert.DoesNotContain("Exception", text, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain("Win32", text, StringComparison.OrdinalIgnoreCase);
        }
    }

    // ── 5. 重试目标保存原链接 ────────────────────────────────────────

    [Fact]
    public void 重试目标保存原操作_商店条目带网页回退_官网条目不带()
    {
        var store = new CatalogItem("vscode", "VS Code", "开发工具", "Microsoft",
            CatalogSourceKind.MicrosoftStore, StoreProductId: "XP9KHM4BK9FZ7Q",
            OfficialUrl: "https://code.visualstudio.com/");
        var web = new CatalogItem("vlc", "VLC", "媒体播放", "VideoLAN",
            CatalogSourceKind.OfficialWebsite, OfficialUrl: "https://www.videolan.org/vlc/");

        var storeTarget = CatalogRetryTarget.From(store);
        var webTarget = CatalogRetryTarget.From(web);

        Assert.Equal("ms-windows-store://pdp/?ProductId=XP9KHM4BK9FZ7Q", storeTarget.PrimaryUrl);
        Assert.Equal("https://apps.microsoft.com/detail/XP9KHM4BK9FZ7Q", storeTarget.StoreWebFallbackUrl);
        Assert.True(storeTarget.IsStoreItem);
        Assert.Equal("https://www.videolan.org/vlc/", webTarget.PrimaryUrl);
        Assert.Null(webTarget.StoreWebFallbackUrl);
        Assert.False(webTarget.IsStoreItem);
    }

    // ── 6. 权限重试状态机（假启动器 / 假授权器） ─────────────────────

    private static readonly CatalogLaunchAttempt WebOpened = new(
        true, CatalogLaunchRoute.ShellExecute, "https://example.com/download");

    private static readonly CatalogLaunchAttempt StoreOpened = new(
        true, CatalogLaunchRoute.ShellExecute, "ms-windows-store://pdp/?ProductId=XP9KHM4BK9FZ7Q");

    private static CatalogLaunchAttempt PermissionDenied(CatalogRetryTarget target)
        => new(false, CatalogLaunchRoute.None, target.PrimaryUrl, CatalogLaunchFailureKind.AccessDenied);

    [Fact]
    public void 普通打开成功_显示已打开且不出现权限入口()
    {
        var opened = new List<CatalogRetryTarget>();
        var coordinator = new CatalogNavigationCoordinator(
            target => { opened.Add(target); return WebOpened; },
            () => throw new InvalidOperationException("成功路径不应请求权限"));

        coordinator.Open(WebTarget("VLC"));

        Assert.Single(opened);
        Assert.False(coordinator.HasPendingPermissionRetry);
        Assert.False(coordinator.CanRequestPermissionRetry);
        Assert.Equal(string.Empty, coordinator.PermissionPromptText);
        Assert.Equal("已打开：VLC", coordinator.StatusText);
    }

    [Fact]
    public void 商店协议失败后回退网页成功_提示已改为打开商店网页()
    {
        var target = StoreTarget("VS Code");
        var coordinator = new CatalogNavigationCoordinator(
            _ => new CatalogLaunchAttempt(true, CatalogLaunchRoute.StoreWebFallback, target.StoreWebFallbackUrl!),
            () => throw new InvalidOperationException("成功路径不应请求权限"));

        coordinator.Open(target);

        Assert.False(coordinator.HasPendingPermissionRetry);
        Assert.Equal("商店链接打开失败，已改为打开商店网页：VS Code", coordinator.StatusText);
    }

    [Fact]
    public void 非权限失败不出现一键申请权限入口_只提示手动访问()
    {
        var target = WebTarget("7-Zip");
        var coordinator = new CatalogNavigationCoordinator(
            t => new CatalogLaunchAttempt(false, CatalogLaunchRoute.None, t.PrimaryUrl, CatalogLaunchFailureKind.NoAssociation),
            () => throw new InvalidOperationException("无关联不应请求权限"));

        coordinator.Open(target);

        Assert.False(coordinator.HasPendingPermissionRetry);
        Assert.Equal(string.Empty, coordinator.PermissionPromptText);
        Assert.Contains("请手动访问：https://example.com/download", coordinator.StatusText);
        Assert.Contains("没有关联", coordinator.StatusText);
    }

    [Theory]
    [InlineData(CatalogLaunchFailureKind.HandlerNotFound)]
    [InlineData(CatalogLaunchFailureKind.Cancelled)]
    [InlineData(CatalogLaunchFailureKind.LaunchFailed)]
    [InlineData(CatalogLaunchFailureKind.InvalidUri)]
    public void 普通启动失败不误报为权限问题(CatalogLaunchFailureKind kind)
    {
        var target = WebTarget();
        var coordinator = new CatalogNavigationCoordinator(
            t => new CatalogLaunchAttempt(false, CatalogLaunchRoute.None, t.PrimaryUrl, kind),
            () => throw new InvalidOperationException("普通失败不应请求权限"));

        coordinator.Open(target);

        Assert.False(coordinator.HasPendingPermissionRetry);
        Assert.Contains("请手动访问：https://example.com/download", coordinator.StatusText);
    }

    [Theory]
    [InlineData(CatalogLaunchFailureKind.AccessDenied)]
    [InlineData(CatalogLaunchFailureKind.ElevationRequired)]
    [InlineData(CatalogLaunchFailureKind.ElevatedShellUnavailable)]
    public void 权限相关失败保存原操作并显示申请权限入口(CatalogLaunchFailureKind kind)
    {
        var target = WebTarget("示例软件");
        var coordinator = new CatalogNavigationCoordinator(
            t => new CatalogLaunchAttempt(false, CatalogLaunchRoute.None, t.PrimaryUrl, kind),
            () => Task.FromResult(CatalogPermissionGrant.Granted));

        coordinator.Open(target);

        Assert.True(coordinator.HasPendingPermissionRetry);
        Assert.True(coordinator.CanRequestPermissionRetry);
        Assert.Equal(target, coordinator.PendingTarget);
        Assert.False(string.IsNullOrWhiteSpace(coordinator.PermissionPromptText));
        Assert.Contains("示例软件", coordinator.PermissionPromptText);
        Assert.Contains("https://example.com/download", coordinator.StatusText);
        Assert.Equal(
            kind == CatalogLaunchFailureKind.ElevatedShellUnavailable ? "以普通方式重试" : "申请权限并重试",
            coordinator.RetryActionText);
    }

    [Fact]
    public async Task 授权成功后以相同原操作重试_成功后清除待重试项()
    {
        var target = WebTarget("示例软件");
        var calls = new List<CatalogRetryTarget>();
        var grantRequests = 0;
        var coordinator = new CatalogNavigationCoordinator(
            t =>
            {
                calls.Add(t);
                return calls.Count == 1 ? PermissionDenied(t) : WebOpened;
            },
            () =>
            {
                grantRequests++;
                return Task.FromResult(CatalogPermissionGrant.Granted);
            });

        coordinator.Open(target);
        Assert.Single(calls);
        Assert.True(coordinator.HasPendingPermissionRetry);

        await coordinator.RequestPermissionAndRetryAsync();

        Assert.Equal(1, grantRequests);
        Assert.Equal(2, calls.Count);
        Assert.Equal(target, calls[0]);
        Assert.Equal(target, calls[1]);
        Assert.False(coordinator.HasPendingPermissionRetry);
        Assert.False(coordinator.IsAuthorizing);
        Assert.Equal("已获得权限确认，已打开：示例软件", coordinator.StatusText);
    }

    [Fact]
    public async Task 授权成功后商店回退网页_提示已获得权限确认并改用商店网页()
    {
        var target = StoreTarget("VS Code");
        var calls = 0;
        var coordinator = new CatalogNavigationCoordinator(
            t =>
            {
                calls++;
                return calls == 1
                    ? PermissionDenied(t)
                    : new CatalogLaunchAttempt(true, CatalogLaunchRoute.StoreWebFallback, t.StoreWebFallbackUrl!);
            },
            () => Task.FromResult(CatalogPermissionGrant.Granted));

        coordinator.Open(target);
        await coordinator.RequestPermissionAndRetryAsync();

        // 重试保存的是商店深链与原网页回退，而不是被改成普通官网。
        Assert.Equal(2, calls);
        Assert.False(coordinator.HasPendingPermissionRetry);
        Assert.Contains("已获得权限确认", coordinator.StatusText);
        Assert.Contains("改用商店网页打开：VS Code", coordinator.StatusText);
    }

    [Fact]
    public async Task 用户取消UAC_不重试且保留待重试项可再次触发()
    {
        var target = WebTarget("示例软件");
        var openCalls = 0;
        var grantCalls = 0;
        var coordinator = new CatalogNavigationCoordinator(
            t => { openCalls++; return openCalls == 1 ? PermissionDenied(t) : WebOpened; },
            () =>
            {
                grantCalls++;
                return Task.FromResult(grantCalls == 1
                    ? CatalogPermissionGrant.Cancelled
                    : CatalogPermissionGrant.Granted);
            });

        coordinator.Open(target);
        await coordinator.RequestPermissionAndRetryAsync();

        Assert.Equal(1, openCalls);
        Assert.Equal(1, grantCalls);
        Assert.True(coordinator.HasPendingPermissionRetry);
        Assert.True(coordinator.CanRequestPermissionRetry);
        Assert.Equal(target, coordinator.PendingTarget);
        Assert.Contains("已取消权限申请", coordinator.StatusText);
        Assert.Contains("https://example.com/download", coordinator.StatusText);

        // A0.016-fix：再次点击重试时不再重复弹 UAC（上次授权被用户取消属“未确认”失败），
        // 直接经普通桌面路径打开成功。
        await coordinator.RequestPermissionAndRetryAsync();
        Assert.Equal(1, grantCalls);
        Assert.Equal(2, openCalls);
        Assert.False(coordinator.HasPendingPermissionRetry);
        Assert.Equal("已打开：示例软件", coordinator.StatusText);
    }

    [Theory]
    [InlineData(CatalogPermissionGrant.Unavailable)]
    [InlineData(CatalogPermissionGrant.Failed)]
    public async Task 授权助手机制失败_保留待重试项且不重试打开(CatalogPermissionGrant grant)
    {
        var target = WebTarget("示例软件");
        var openCalls = 0;
        var coordinator = new CatalogNavigationCoordinator(
            t => { openCalls++; return PermissionDenied(t); },
            () => Task.FromResult(grant));

        coordinator.Open(target);
        await coordinator.RequestPermissionAndRetryAsync();

        Assert.Equal(1, openCalls);
        Assert.True(coordinator.HasPendingPermissionRetry);
        Assert.True(coordinator.CanRequestPermissionRetry);
        Assert.Equal(target, coordinator.PendingTarget);
        Assert.Contains("https://example.com/download", coordinator.StatusText);
        Assert.False(coordinator.IsAuthorizing);
    }

    [Fact]
    public async Task 授权器抛出异常_转为可读失败且待重试项仍保留()
    {
        var target = WebTarget("示例软件");
        var openCalls = 0;
        var coordinator = new CatalogNavigationCoordinator(
            t => { openCalls++; return PermissionDenied(t); },
            () => throw new InvalidOperationException("secret exception text"));

        coordinator.Open(target);
        await coordinator.RequestPermissionAndRetryAsync();

        Assert.Equal(1, openCalls);
        Assert.True(coordinator.HasPendingPermissionRetry);
        Assert.True(coordinator.CanRequestPermissionRetry);
        Assert.DoesNotContain("secret", coordinator.StatusText, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("权限申请未完成", coordinator.StatusText);
    }

    [Fact]
    public async Task 授权确认进行中_禁用重试且重复点击不会重复弹UAC()
    {
        var target = WebTarget("示例软件");
        var gate = new TaskCompletionSource<CatalogPermissionGrant>(TaskCreationOptions.RunContinuationsAsynchronously);
        var grantCalls = 0;
        var coordinator = new CatalogNavigationCoordinator(
            t => PermissionDenied(t),
            () =>
            {
                grantCalls++;
                return gate.Task;
            });

        coordinator.Open(target);
        var first = coordinator.RequestPermissionAndRetryAsync();

        Assert.True(coordinator.IsAuthorizing);
        Assert.False(coordinator.CanRequestPermissionRetry);
        Assert.Equal("正在申请权限…", coordinator.RetryActionText);

        // 进行中再次触发（按钮已禁用，状态机也拒绝）。
        await coordinator.RequestPermissionAndRetryAsync();
        Assert.Equal(1, grantCalls);

        gate.SetResult(CatalogPermissionGrant.Granted);
        await first;

        Assert.False(coordinator.IsAuthorizing);
        Assert.Equal(1, grantCalls);
    }

    [Fact]
    public async Task 检测到提升Edge实例但已交普通桌面发起_仍提示冲突并保留重试入口()
    {
        var target = WebTarget("示例软件");
        var coordinator = new CatalogNavigationCoordinator(
            t => new CatalogLaunchAttempt(
                true,
                CatalogLaunchRoute.Explorer,
                t.PrimaryUrl,
                CatalogLaunchFailureKind.None,
                ElevatedEdgeConflict: true),
            () => Task.FromResult(CatalogPermissionGrant.Granted));

        coordinator.Open(target);

        Assert.True(coordinator.HasPendingPermissionRetry);
        Assert.Equal("申请权限并重试", coordinator.RetryActionText);
        Assert.Contains("Microsoft Edge", coordinator.PermissionPromptText);
        Assert.Contains("以提升权限运行", coordinator.PermissionPromptText);
        Assert.Contains("普通桌面", coordinator.StatusText);
        Assert.Contains("https://example.com/download", coordinator.StatusText);

        await coordinator.RequestPermissionAndRetryAsync();
        Assert.True(coordinator.HasPendingPermissionRetry);
        Assert.Contains("已再次通过普通桌面方式请求打开", coordinator.StatusText);
        Assert.Contains("Microsoft Edge", coordinator.StatusText);
    }

    [Fact]
    public async Task 提权态委托普通桌面失败_按钮改为普通方式重试且不重复申请UAC()
    {
        var target = StoreTarget("VS Code");
        var routes = new List<CatalogLaunchRoute>();
        var grantCalls = 0;
        var coordinator = new CatalogNavigationCoordinator(
            t =>
            {
                routes.Add(CatalogLaunchRoute.Explorer);
                return routes.Count == 1
                    ? new CatalogLaunchAttempt(false, CatalogLaunchRoute.None, t.PrimaryUrl, CatalogLaunchFailureKind.ElevatedShellUnavailable)
                    : StoreOpened;
            },
            () => { grantCalls++; return Task.FromResult(CatalogPermissionGrant.Granted); },
            isAlreadyElevated: () => true);

        coordinator.Open(target);
        Assert.True(coordinator.HasPendingPermissionRetry);
        Assert.Equal("以普通方式重试", coordinator.RetryActionText);
        Assert.Equal("ms-windows-store://pdp/?ProductId=XP9KHM4BK9FZ7Q", coordinator.PendingTarget!.PrimaryUrl);

        await coordinator.RequestPermissionAndRetryAsync();

        Assert.Equal(0, grantCalls);
        Assert.Equal(2, routes.Count);
        Assert.False(coordinator.HasPendingPermissionRetry);
        Assert.Equal("已打开：VS Code", coordinator.StatusText);
    }

    [Fact]
    public void 打开委托抛异常_转为通用失败提示且不泄露异常文本()
    {
        var target = WebTarget("示例软件");
        var coordinator = new CatalogNavigationCoordinator(
            _ => throw new System.ComponentModel.Win32Exception(5, "explorer secret"),
            () => Task.FromResult(CatalogPermissionGrant.Granted));

        var exception = Record.Exception(() => coordinator.Open(target));

        Assert.Null(exception);
        Assert.False(coordinator.HasPendingPermissionRetry);
        Assert.Contains("请手动访问：https://example.com/download", coordinator.StatusText);
        Assert.DoesNotContain("secret", coordinator.StatusText, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void 未通过权限导致打开其他条目_待重试项被替换为新条目()
    {
        var first = WebTarget("第一个");
        var second = StoreTarget("第二个");
        var coordinator = new CatalogNavigationCoordinator(
            t => PermissionDenied(t),
            () => Task.FromResult(CatalogPermissionGrant.Granted));

        coordinator.Open(first);
        Assert.Equal(first, coordinator.PendingTarget);

        coordinator.Open(second);
        Assert.Equal(second, coordinator.PendingTarget);
        Assert.Equal("ms-windows-store://pdp/?ProductId=XP9KHM4BK9FZ7Q", coordinator.PendingTarget!.PrimaryUrl);
        Assert.Contains("第二个", coordinator.PermissionPromptText);
    }

    // ── 6.5 A0.016-fix：未确认授权后不再反复弹 UAC ───────────────────

    [Fact]
    public void 授权失败响应应正确识别未确认类失败()
    {
        // 未确认：取消 / 超时 / 未返回结果。
        Assert.True(CatalogPermissionOutcome.IsUnconfirmedFailure(
            ElevatedResponse.Fail("用户取消了提权请求")));
        Assert.True(CatalogPermissionOutcome.IsUnconfirmedFailure(
            ElevatedResponse.Fail("提权进程超时（可能用户未确认 UAC）")));
        Assert.True(CatalogPermissionOutcome.IsUnconfirmedFailure(
            ElevatedResponse.Fail("提权进程异常退出（退出码 1），可能用户取消了 UAC")));
        Assert.True(CatalogPermissionOutcome.IsUnconfirmedFailure(
            ElevatedResponse.Fail("提权进程未返回结果")));

        // 已确认成功 / 真正的失败不是未确认。
        Assert.False(CatalogPermissionOutcome.IsUnconfirmedFailure(ElevatedResponse.Ok([])));
        Assert.False(CatalogPermissionOutcome.IsUnconfirmedFailure(
            ElevatedResponse.Fail("签名校验失败")));
        Assert.False(CatalogPermissionOutcome.IsUnconfirmedFailure(
            ElevatedResponse.Fail("提权助手不存在：C:\\x\\LifeForEasy.Elevated.exe")));
        Assert.False(CatalogPermissionOutcome.IsUnconfirmedFailure(null));
    }

    [Fact]
    public async Task 授权被取消后再次重试_不再重复申请UAC_直接普通路径打开()
    {
        var target = WebTarget("示例软件");
        var grantCalls = 0;
        var openCalls = 0;
        var coordinator = new CatalogNavigationCoordinator(
            t =>
            {
                openCalls++;
                // 第二次打开（不再弹 UAC 后的普通路径重试）成功。
                return openCalls == 1 ? PermissionDenied(t) : WebOpened;
            },
            () =>
            {
                grantCalls++;
                return Task.FromResult(CatalogPermissionGrant.Cancelled);
            });

        coordinator.Open(target);
        await coordinator.RequestPermissionAndRetryAsync();

        // 第一次：权限失败 + 弹 UAC 被取消。
        Assert.Equal(1, grantCalls);
        Assert.True(coordinator.HasPendingPermissionRetry);
        Assert.Contains("已取消权限申请", coordinator.StatusText);

        // 再次点击重试：不重复弹 UAC，直接普通路径打开成功。
        await coordinator.RequestPermissionAndRetryAsync();
        Assert.Equal(1, grantCalls);
        Assert.Equal(2, openCalls);
        Assert.False(coordinator.HasPendingPermissionRetry);
        Assert.Equal("已打开：示例软件", coordinator.StatusText);
    }

    [Fact]
    public async Task 授权超时失败后重试_不再重复申请UAC()
    {
        var target = WebTarget("示例软件");
        var grantCalls = 0;
        var openCalls = 0;
        var coordinator = new CatalogNavigationCoordinator(
            t =>
            {
                openCalls++;
                // 第二次打开（不再弹 UAC 后的普通路径重试）成功。
                return openCalls == 1 ? PermissionDenied(t) : WebOpened;
            },
            () =>
            {
                grantCalls++;
                // Failed：真实链路中对应超时 / 未返回结果（合成响应带"超时"关键词）。
                return Task.FromResult(CatalogPermissionGrant.Failed);
            });

        coordinator.Open(target);
        await coordinator.RequestPermissionAndRetryAsync();

        // 第一次：权限失败 + 弹 UAC 超时（未确认类失败），保留待重试。
        Assert.Equal(1, grantCalls);
        Assert.True(coordinator.HasPendingPermissionRetry);
        Assert.Contains("不再重复申请权限", coordinator.StatusText);

        // A0.016-fix：再次点击重试时不再重复弹 UAC，直接普通路径打开成功。
        await coordinator.RequestPermissionAndRetryAsync();
        Assert.Equal(1, grantCalls);
        Assert.Equal(2, openCalls);
        Assert.False(coordinator.HasPendingPermissionRetry);
        Assert.Equal("已打开：示例软件", coordinator.StatusText);
    }

    [Fact]
    public async Task 授权助手机制不可用后重试_不再重复申请UAC()
    {
        var target = WebTarget("示例软件");
        var grantCalls = 0;
        var openCalls = 0;
        var coordinator = new CatalogNavigationCoordinator(
            t =>
            {
                openCalls++;
                return openCalls == 1 ? PermissionDenied(t) : WebOpened;
            },
            () =>
            {
                grantCalls++;
                return Task.FromResult(CatalogPermissionGrant.Unavailable);
            });

        coordinator.Open(target);
        await coordinator.RequestPermissionAndRetryAsync();

        // 助手缺失属真实失败（不是未确认），保留原提示与待重试项。
        Assert.Equal(1, grantCalls);
        Assert.True(coordinator.HasPendingPermissionRetry);
        Assert.Contains("权限助手不可用", coordinator.StatusText);

        // 但重试时同样不再重复弹 UAC（助手都不可用，再弹也不会成功），直接普通路径。
        await coordinator.RequestPermissionAndRetryAsync();
        Assert.Equal(1, grantCalls);
        Assert.Equal(2, openCalls);
        Assert.False(coordinator.HasPendingPermissionRetry);
        Assert.Equal("已打开：示例软件", coordinator.StatusText);
    }

    [Fact]
    public async Task 授权成功打开后_再次权限失败仍会正常申请确认()
    {
        var target = WebTarget("示例软件");
        var grantCalls = 0;
        var openCalls = 0;
        var coordinator = new CatalogNavigationCoordinator(
            t =>
            {
                openCalls++;
                // 序列：1 拒绝 → 重试 2 成功 → 成功后清空记忆 → 3 拒绝（应重新弹确认）。
                return openCalls == 2 ? WebOpened : PermissionDenied(t);
            },
            () =>
            {
                grantCalls++;
                return Task.FromResult(CatalogPermissionGrant.Granted);
            });

        coordinator.Open(target);
        await coordinator.RequestPermissionAndRetryAsync();

        // 授权成功后重试打开成功，待重试项清除。
        Assert.False(coordinator.HasPendingPermissionRetry);
        Assert.Contains("已打开：示例软件", coordinator.StatusText);

        // 成功后清空未确认记忆：再来一次权限类失败会重新申请确认（grantCalls 再次递增）。
        coordinator.Open(target);
        await coordinator.RequestPermissionAndRetryAsync();
        Assert.Equal(2, grantCalls);
        Assert.True(coordinator.HasPendingPermissionRetry);
    }

    // ── 6.6 A0.016-fix2：路由收敛为「普通态 ShellExecute / 提权态普通用户令牌」 ─────

    [Fact]
    public void 普通态网页始终直接ShellExecute_不再产生explorer路线()
    {
        // 旧策略在探测到提升 Edge 实例时只走 explorer——实机证明 explorer 路线对商店会打开
        // “文档”文件夹，对 https 也无法避免提升 Edge 冲突；现在统一直接 ShellExecute。
        var routes = CatalogLaunchPolicy.BuildRoutes(
            CatalogUriClass.Web, currentProcessElevated: false, hasElevatedEdge: true);
        Assert.Equal([CatalogLaunchRoute.ShellExecute], routes);

        var withFlag = CatalogLaunchPolicy.BuildRoutes(
            CatalogUriClass.Web, currentProcessElevated: false, hasElevatedEdge: true, elevatedEdgeRouteFailed: true);
        Assert.Equal([CatalogLaunchRoute.ShellExecute], withFlag);
    }

    [Fact]
    public void 商店深链普通态只走ShellExecute_不再用explorer兜底()
    {
        // explorer.exe 收到 ms-windows-store:// 参数会打开“文档”而不是商店，不能作为兜底；
        // 商店深链失败后由 SystemUriLauncher 走商店网页回退（https，普通 ShellExecute 可打开）。
        Assert.Equal(
            [CatalogLaunchRoute.ShellExecute],
            CatalogLaunchPolicy.BuildRoutes(CatalogUriClass.Store, currentProcessElevated: false, hasElevatedEdge: true));
        Assert.Equal(
            [CatalogLaunchRoute.ShellExecute],
            CatalogLaunchPolicy.BuildRoutes(CatalogUriClass.Store, currentProcessElevated: false, hasElevatedEdge: false));
    }

    [Fact]
    public void 提权态统一走普通用户令牌_不因Edge探测或回退参数改变()
    {
        // 提权态网页与商店都经普通用户关联令牌发起，绝不直接 ShellExecute，也不走 explorer。
        Assert.Equal(
            [CatalogLaunchRoute.NormalUserShell],
            CatalogLaunchPolicy.BuildRoutes(CatalogUriClass.Web, currentProcessElevated: true, hasElevatedEdge: false, elevatedEdgeRouteFailed: true));
        Assert.Equal(
            [CatalogLaunchRoute.NormalUserShell],
            CatalogLaunchPolicy.BuildRoutes(CatalogUriClass.Store, currentProcessElevated: true, hasElevatedEdge: true));
    }

    [Fact]
    public void 没有待重试项时调用申请重试是空操作()
    {
        var grantCalls = 0;
        var coordinator = new CatalogNavigationCoordinator(
            _ => WebOpened,
            () => { grantCalls++; return Task.FromResult(CatalogPermissionGrant.Granted); });

        coordinator.Open(WebTarget());
        var task = coordinator.RequestPermissionAndRetryAsync();

        Assert.True(task.IsCompletedSuccessfully);
        Assert.Equal(0, grantCalls);
        Assert.Equal("已打开：示例软件", coordinator.StatusText);
    }

    // ── 7. 提权响应映射授权结果 ──────────────────────────────────────

    [Fact]
    public void 提权响应应映射为授权结果分类()
    {
        Assert.Equal(CatalogPermissionGrant.Granted, CatalogPermissionOutcome.FromResponse(ElevatedResponse.Ok([])));
        Assert.Equal(CatalogPermissionGrant.Cancelled,
            CatalogPermissionOutcome.FromResponse(ElevatedResponse.Fail("用户取消了提权请求")));
        Assert.Equal(CatalogPermissionGrant.Unavailable,
            CatalogPermissionOutcome.FromResponse(ElevatedResponse.Fail("提权助手不存在：C:\\x\\LifeForEasy.Elevated.exe")));
        Assert.Equal(CatalogPermissionGrant.Failed,
            CatalogPermissionOutcome.FromResponse(ElevatedResponse.Fail("提权进程超时（可能用户未确认 UAC）")));
        Assert.Equal(CatalogPermissionGrant.Failed, CatalogPermissionOutcome.FromResponse(null));
    }
}
