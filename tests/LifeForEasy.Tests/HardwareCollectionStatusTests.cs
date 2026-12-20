using System.Reflection;
using System.Runtime.InteropServices;
using System.Text.Json;
using LifeForEasy.Core.Abstractions;
using LifeForEasy.Core.Elevation;
using LifeForEasy.Core.Hardware;
using Xunit;

namespace LifeForEasy.Tests;

/// <summary>
/// 硬件采集状态码、异常降级与权限合并逻辑测试（A0.015 BUG-1）。
/// 只覆盖纯逻辑与可注入的假探测器，不访问真实 WMI/注册表，不启动 UI。
/// </summary>
public sealed class HardwareCollectionStatusTests
{
    private sealed class FakeDetector(Func<HardwareSnapshot> detect) : IHardwareDetector
    {
        public HardwareSnapshot Detect() => detect();
    }

    private static SecurityInfo MakeSecurity(
        string value = SecurityInfo.Enabled,
        HardwareCollectionStatus status = HardwareCollectionStatus.Success)
        => new(value, value, value, value, value, value, value)
        {
            SecureBootStatus = status,
            TpmVersionStatus = status,
            TpmStateStatus = status,
            DeviceEncryptionStatus = status,
            HyperVStatus = status,
            CpuVirtualizationStatus = status,
            VirtualizationBasedSecurityStatus = status,
        };

    private static HardwareSnapshot MakeSnapshot(SecurityInfo? security = null)
        => new(
            "Windows 11",
            "26100",
            "Test CPU",
            8,
            16L * 1024 * 1024 * 1024,
            [],
            DateTimeOffset.UtcNow,
            Security: security);

    private static HardwareField SecurityField(string name, string value, HardwareCollectionStatus status)
        => new(name, value, "test", status);

    private static HardwareReport MakeReport(params HardwareField[] fields)
        => new([new HardwareGroup(HardwareReport.SecurityKey, "安全与虚拟化", fields)]);

    [Theory]
    [InlineData(typeof(FileNotFoundException))]
    [InlineData(typeof(FileLoadException))]
    [InlineData(typeof(BadImageFormatException))]
    [InlineData(typeof(TypeLoadException))]
    [InlineData(typeof(MissingMethodException))]
    public void 程序集与类型加载失败应归类为组件不可用(Type exceptionType)
    {
        var exception = (Exception)Activator.CreateInstance(exceptionType)!;

        Assert.Equal(HardwareCollectionStatus.ComponentUnavailable, HardwareCollectionStatusRules.ClassifyException(exception));
        Assert.True(HardwareCollectionStatusRules.IsComponentLoadFailure(exception));
    }

    [Fact]
    public void 嵌套在聚合异常中的加载失败也应识别为组件不可用()
    {
        var aggregate = new AggregateException(
            new InvalidOperationException("outer"),
            new FileNotFoundException("Could not load file or assembly 'System.Management'"));

        Assert.Equal(HardwareCollectionStatus.ComponentUnavailable, HardwareCollectionStatusRules.ClassifyException(aggregate));
    }

    [Fact]
    public void 反射类型加载异常应归类为组件不可用()
    {
        var ex = new ReflectionTypeLoadException([typeof(SecurityInfo)], [new FileNotFoundException("missing")]);

        Assert.Equal(HardwareCollectionStatus.ComponentUnavailable, HardwareCollectionStatusRules.ClassifyException(ex));
    }

    [Fact]
    public void 类型初始化异常应归类为组件不可用()
    {
        var ex = new TypeInitializationException("System.Management.ManagementScope", new FileNotFoundException("missing"));

        Assert.Equal(HardwareCollectionStatus.ComponentUnavailable, HardwareCollectionStatusRules.ClassifyException(ex));
    }
    [Theory]
    [InlineData(typeof(UnauthorizedAccessException))]
    [InlineData(typeof(System.Security.SecurityException))]
    public void 权限类异常应归类为权限不足(Type exceptionType)
    {
        var exception = (Exception)Activator.CreateInstance(exceptionType)!;

        Assert.Equal(HardwareCollectionStatus.PermissionDenied, HardwareCollectionStatusRules.ClassifyException(exception));
    }

    [Theory]
    [InlineData(typeof(InvalidOperationException))]
    [InlineData(typeof(COMException))]
    [InlineData(typeof(TimeoutException))]
    [InlineData(typeof(IOException))]
    public void 查询与底层调用失败应归类为查询失败(Type exceptionType)
    {
        var exception = (Exception)Activator.CreateInstance(exceptionType)!;

        Assert.Equal(HardwareCollectionStatus.QueryFailed, HardwareCollectionStatusRules.ClassifyException(exception));
    }

    [Fact]
    public void 未分类异常应归类为采集失败()
    {
        Assert.Equal(
            HardwareCollectionStatus.Failed,
            HardwareCollectionStatusRules.ClassifyException(new InvalidCastException("boom")));
        Assert.Equal(
            HardwareCollectionStatus.Unknown,
            HardwareCollectionStatusRules.ClassifyException(null));
    }

    [Fact]
    public void ManagementException的访问拒绝错误码通过反射识别为权限不足而不直接依赖类型()
    {
        // AccessDenied = 2（ManagementStatus.AccessDenied）；ErrorCode 只读，
        // 用反射写入其后备字段构造，模拟真实 WMI 返回的错误码。
        var errorCodeField = typeof(System.Management.ManagementException).GetField(
            "errorCode",
            BindingFlags.Instance | BindingFlags.NonPublic)!;
        Assert.NotNull(errorCodeField);

        var managementException = new System.Management.ManagementException("拒绝访问", new InvalidOperationException());
        errorCodeField.SetValue(managementException, System.Management.ManagementStatus.AccessDenied);

        Assert.Equal(HardwareCollectionStatus.PermissionDenied, HardwareCollectionStatusRules.ClassifyException(managementException));

        var other = new System.Management.ManagementException("命名空间不可用", new InvalidOperationException());
        errorCodeField.SetValue(other, System.Management.ManagementStatus.InvalidNamespace);
        Assert.Equal(HardwareCollectionStatus.QueryFailed, HardwareCollectionStatusRules.ClassifyException(other));
    }

    [Theory]
    [InlineData("权限不足", HardwareCollectionStatus.PermissionDenied)]
    [InlineData("组件不可用", HardwareCollectionStatus.ComponentUnavailable)]
    [InlineData("查询失败", HardwareCollectionStatus.QueryFailed)]
    [InlineData("采集失败", HardwareCollectionStatus.Failed)]
    [InlineData("未检测到 TPM", HardwareCollectionStatus.NotFound)]
    [InlineData("已启用", HardwareCollectionStatus.Success)]
    [InlineData("2.0", HardwareCollectionStatus.Success)]
    [InlineData("", HardwareCollectionStatus.Unknown)]
    [InlineData("未知", HardwareCollectionStatus.Unknown)]
    [InlineData(null, HardwareCollectionStatus.Unknown)]
    public void 展示文本应能推断出兼容的字段状态(string? value, HardwareCollectionStatus expected)
    {
        Assert.Equal(expected, HardwareCollectionStatusRules.InferFromValue(value));
    }

    [Fact]
    public void 状态文本映射不应包含异常消息()
    {
        Assert.Equal(SecurityInfo.PermissionDenied, HardwareCollectionStatusRules.ToFieldText(HardwareCollectionStatus.PermissionDenied));
        Assert.Equal(SecurityInfo.ComponentUnavailable, HardwareCollectionStatusRules.ToFieldText(HardwareCollectionStatus.ComponentUnavailable));
        Assert.Equal(SecurityInfo.QueryFailed, HardwareCollectionStatusRules.ToFieldText(HardwareCollectionStatus.QueryFailed));
        Assert.Equal(SecurityInfo.CollectionFailed, HardwareCollectionStatusRules.ToFieldText(HardwareCollectionStatus.Failed));
        Assert.Equal(SecurityInfo.Unknown, HardwareCollectionStatusRules.ToFieldText(HardwareCollectionStatus.Unknown));
    }

    [Fact]
    public void 安全读取包装遇到异常时返回状态码且不泄露异常消息()
    {
        const string secret = "Could not load file or assembly 'System.Management, Version=9.0.0.0'";

        var (value, status) = HardwareCollectionStatusRules.SafeRead<string>(
            () => throw new FileNotFoundException(secret),
            "未知",
            "TPM");

        Assert.Equal("未知", value);
        Assert.Equal(HardwareCollectionStatus.ComponentUnavailable, status);
        Assert.DoesNotContain("Could not load", value, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void 字段状态优先于文本推断且旧构造方式仍可推断()
    {
        // 旧写法（不传状态码）：按文本推断。
        var legacy = new HardwareField("TPM 版本", SecurityInfo.PermissionDenied, "src");
        Assert.Equal(HardwareCollectionStatus.PermissionDenied, legacy.EffectiveStatus);
        Assert.True(legacy.IsPermissionDenied);
        Assert.False(legacy.IsCollectionFailure);

        // 显式状态码。
        var component = new HardwareField("TPM 版本", "组件不可用", "src", HardwareCollectionStatus.ComponentUnavailable);
        Assert.Equal(HardwareCollectionStatus.ComponentUnavailable, component.EffectiveStatus);
        Assert.False(component.IsPermissionDenied);
        Assert.True(component.IsCollectionFailure);

        // 缺失字段显示“未知”。
        var missing = new HardwareField("TPM 版本", "", "src");
        Assert.True(missing.IsMissing);
        Assert.Equal(HardwareReport.UnknownText, missing.DisplayValue);
    }

    [Fact]
    public void 快照状态码应映射到安全分组字段且逐字段区分()
    {
        var security = new SecurityInfo(
            SecurityInfo.Enabled,
            SecurityInfo.PermissionDenied,
            SecurityInfo.PermissionDenied,
            SecurityInfo.PermissionDenied,
            SecurityInfo.Unknown,
            SecurityInfo.Disabled,
            "查询失败")
        {
            SecureBootStatus = HardwareCollectionStatus.Success,
            TpmVersionStatus = HardwareCollectionStatus.PermissionDenied,
            TpmStateStatus = HardwareCollectionStatus.PermissionDenied,
            DeviceEncryptionStatus = HardwareCollectionStatus.PermissionDenied,
            HyperVStatus = HardwareCollectionStatus.NotFound,
            CpuVirtualizationStatus = HardwareCollectionStatus.Success,
            VirtualizationBasedSecurityStatus = HardwareCollectionStatus.QueryFailed,
        };

        var report = HardwareReport.FromSnapshot(MakeSnapshot(security));
        var group = report.Find(HardwareReport.SecurityKey)!;

        Assert.Equal(7, group.Fields.Count);
        Assert.Equal(HardwareCollectionStatus.Success, group.Fields.Single(f => f.Name == "安全启动").EffectiveStatus);
        Assert.Equal(HardwareCollectionStatus.PermissionDenied, group.Fields.Single(f => f.Name == "TPM 版本").EffectiveStatus);
        Assert.Equal(HardwareCollectionStatus.QueryFailed, group.Fields.Single(f => f.Name == "基于虚拟化的安全性（VBS）").EffectiveStatus);
        Assert.Equal(HardwareCollectionStatus.NotFound, group.Fields.Single(f => f.Name == "Hyper-V").EffectiveStatus);

        // 权限不足字段：只有三处；VBS 查询失败不混入权限不足。
        Assert.True(report.HasPermissionDenied);
        Assert.Equal(3, report.PermissionDeniedFields.Count);
        Assert.Contains("TPM 版本", report.PermissionDeniedFields);
        Assert.DoesNotContain("基于虚拟化的安全性（VBS）", report.PermissionDeniedFields);

        // 采集异常字段：只有 VBS。
        Assert.True(report.HasCollectionFailure);
        Assert.Equal(HardwareCollectionStatus.QueryFailed, report.FailureStatus);
        Assert.Equal(["基于虚拟化的安全性（VBS）"], report.CollectionFailureFields);
        Assert.Equal(HardwareCollectionStatus.QueryFailed, report.CollectionStatus);
    }

    [Fact]
    public void 空快照应保持未知且不误报权限不足或采集失败()
    {
        var report = HardwareReport.FromSnapshot(HardwareSnapshot.Empty);

        Assert.False(report.HasPermissionDenied);
        Assert.False(report.HasCollectionFailure);
        Assert.Equal(HardwareCollectionStatus.Unknown, report.FailureStatus);
        Assert.Equal(HardwareCollectionStatus.Unknown, report.CollectionStatus);
        Assert.Equal(HardwarePermissionState.Unknown, HardwareCollectionStatusRules.DeterminePermissionState(report, adminGranted: false));
        Assert.Equal(HardwareCollectionState.Unknown, HardwareCollectionStatusRules.DetermineCollectionState(report, adminGranted: false));
    }

    [Fact]
    public void 正常的普通权限报告应为无需授权且采集正常()
    {
        var report = HardwareReport.FromSnapshot(MakeSnapshot(MakeSecurity()));
        // 其余分组字段均缺失，但安全分组有值；没有权限不足与失败。
        Assert.False(report.HasPermissionDenied);
        Assert.False(report.HasCollectionFailure);
        Assert.Equal(HardwarePermissionState.NotRequired, HardwareCollectionStatusRules.DeterminePermissionState(report, adminGranted: false));
        Assert.Equal(HardwareCollectionState.Normal, HardwareCollectionStatusRules.DetermineCollectionState(report, adminGranted: false));
    }

    [Fact]
    public void 权限不足报告应显示需要授权而不是采集异常()
    {
        var security = MakeSecurity(SecurityInfo.PermissionDenied, HardwareCollectionStatus.PermissionDenied);
        var report = HardwareReport.FromSnapshot(MakeSnapshot(security));

        Assert.True(report.HasPermissionDenied);
        Assert.False(report.HasCollectionFailure);
        Assert.Equal(HardwarePermissionState.Denied, HardwareCollectionStatusRules.DeterminePermissionState(report, adminGranted: false));
        Assert.Equal(HardwareCollectionState.PermissionRequired, HardwareCollectionStatusRules.DetermineCollectionState(report, adminGranted: false));
    }

    [Fact]
    public void 组件缺失或查询失败不应显示为需要管理员权限()
    {
        var componentReport = MakeReport(
            SecurityField("TPM 版本", SecurityInfo.ComponentUnavailable, HardwareCollectionStatus.ComponentUnavailable),
            SecurityField("TPM 状态", SecurityInfo.ComponentUnavailable, HardwareCollectionStatus.ComponentUnavailable));

        Assert.True(componentReport.HasCollectionFailure);
        Assert.False(componentReport.HasPermissionDenied);
        Assert.Equal(HardwareCollectionStatus.ComponentUnavailable, componentReport.FailureStatus);
        Assert.Equal(HardwarePermissionState.Unavailable, HardwareCollectionStatusRules.DeterminePermissionState(componentReport, adminGranted: false));
        Assert.Equal(HardwareCollectionState.ComponentUnavailable, HardwareCollectionStatusRules.DetermineCollectionState(componentReport, adminGranted: false));

        var queryReport = MakeReport(
            SecurityField("TPM 版本", SecurityInfo.QueryFailed, HardwareCollectionStatus.QueryFailed));
        Assert.Equal(HardwarePermissionState.Unavailable, HardwareCollectionStatusRules.DeterminePermissionState(queryReport, adminGranted: false));
        Assert.Equal(HardwareCollectionState.QueryFailed, HardwareCollectionStatusRules.DetermineCollectionState(queryReport, adminGranted: false));
    }

    [Fact]
    public void 异常优先于权限不足汇总且失败报告不含异常文本()
    {
        var report = MakeReport(
            SecurityField("TPM 版本", SecurityInfo.PermissionDenied, HardwareCollectionStatus.PermissionDenied),
            SecurityField("TPM 状态", SecurityInfo.QueryFailed, HardwareCollectionStatus.QueryFailed));

        Assert.True(report.HasPermissionDenied);
        Assert.True(report.HasCollectionFailure);
        Assert.Equal(HardwareCollectionStatus.QueryFailed, report.FailureStatus);
        Assert.Equal(HardwareCollectionStatus.QueryFailed, report.CollectionStatus);
        Assert.Equal(HardwareCollectionState.QueryFailed, HardwareCollectionStatusRules.DetermineCollectionState(report, adminGranted: false));
        Assert.Equal(HardwarePermissionState.Unavailable, HardwareCollectionStatusRules.DeterminePermissionState(report, adminGranted: false));

        var failure = HardwareReport.CreateFailure(HardwareCollectionStatus.ComponentUnavailable);
        Assert.Equal(6, failure.Groups.Count);
        Assert.True(failure.HasCollectionFailure);
        Assert.False(failure.HasPermissionDenied);
        Assert.All(failure.Groups.SelectMany(g => g.Fields), f =>
        {
            Assert.Equal(SecurityInfo.ComponentUnavailable, f.Value);
            Assert.Equal(HardwareCollectionStatus.ComponentUnavailable, f.Status);
        });
    }

    [Fact]
    public void 管理员合并成功后应清除旧的权限不足与失败状态()
    {
        var freshSecurity = MakeSecurity(SecurityInfo.PermissionDenied, HardwareCollectionStatus.PermissionDenied);
        var fresh = HardwareReport.FromSnapshot(MakeSnapshot(freshSecurity));
        var elevatedSecurity = MakeSecurity(SecurityInfo.Enabled, HardwareCollectionStatus.Success);
        elevatedSecurity = elevatedSecurity with { TpmVersion = "2.0", TpmVersionStatus = HardwareCollectionStatus.Success };
        var elevated = HardwareReport.FromSnapshot(MakeSnapshot(elevatedSecurity));

        Assert.Equal(HardwarePermissionState.Denied, HardwareCollectionStatusRules.DeterminePermissionState(fresh, adminGranted: false));

        var merged = HardwareReport.Merge(fresh, elevated);

        Assert.False(merged.HasPermissionDenied);
        Assert.False(merged.HasCollectionFailure);
        var securityGroup = merged.Find(HardwareReport.SecurityKey)!;
        Assert.Equal("2.0", securityGroup.Fields.Single(f => f.Name == "TPM 版本").DisplayValue);
        Assert.Equal(HardwareCollectionStatus.Success, securityGroup.Fields.Single(f => f.Name == "TPM 版本").EffectiveStatus);
        Assert.Equal(HardwarePermissionState.Granted, HardwareCollectionStatusRules.DeterminePermissionState(merged, adminGranted: true));
        Assert.Equal(HardwareCollectionState.Normal, HardwareCollectionStatusRules.DetermineCollectionState(merged, adminGranted: true));
    }

    [Fact]
    public void 管理员采集失败字段不应覆盖本地已有真实值()
    {
        var fresh = MakeReport(
            SecurityField("安全启动", SecurityInfo.Enabled, HardwareCollectionStatus.Success),
            SecurityField("TPM 版本", SecurityInfo.PermissionDenied, HardwareCollectionStatus.PermissionDenied));
        var elevated = MakeReport(
            SecurityField("安全启动", SecurityInfo.QueryFailed, HardwareCollectionStatus.QueryFailed),
            SecurityField("TPM 版本", "2.0", HardwareCollectionStatus.Success));

        var merged = HardwareReport.Merge(fresh, elevated);
        var fields = merged.Find(HardwareReport.SecurityKey)!.Fields;

        // 管理员侧“查询失败”不覆盖本地已读到的“已启用”。
        Assert.Equal(SecurityInfo.Enabled, fields.Single(f => f.Name == "安全启动").Value);
        Assert.Equal(HardwareCollectionStatus.Success, fields.Single(f => f.Name == "安全启动").EffectiveStatus);
        // 管理员侧成功值优先。
        Assert.Equal("2.0", fields.Single(f => f.Name == "TPM 版本").Value);
        Assert.Equal(HardwareCollectionStatus.Success, fields.Single(f => f.Name == "TPM 版本").EffectiveStatus);
    }

    [Fact]
    public void 管理员侧仍权限不足时保留权限不足且状态为已授权但受限()
    {
        var fresh = MakeReport(SecurityField("TPM 版本", SecurityInfo.PermissionDenied, HardwareCollectionStatus.PermissionDenied));
        var elevated = MakeReport(SecurityField("TPM 版本", SecurityInfo.PermissionDenied, HardwareCollectionStatus.PermissionDenied));

        var merged = HardwareReport.Merge(fresh, elevated);

        Assert.True(merged.HasPermissionDenied);
        Assert.False(merged.HasCollectionFailure);
        Assert.Equal(HardwarePermissionState.Granted, HardwareCollectionStatusRules.DeterminePermissionState(merged, adminGranted: true));
        Assert.Equal(HardwareCollectionState.PermissionRestricted, HardwareCollectionStatusRules.DetermineCollectionState(merged, adminGranted: true));
        // 未授权时同样内容应显示需要授权。
        Assert.Equal(HardwareCollectionState.PermissionRequired, HardwareCollectionStatusRules.DetermineCollectionState(merged, adminGranted: false));
    }

    [Fact]
    public void 管理员侧部分查询失败应优先显示采集异常()
    {
        var fresh = MakeReport(SecurityField("TPM 版本", SecurityInfo.PermissionDenied, HardwareCollectionStatus.PermissionDenied));
        var elevated = MakeReport(
            SecurityField("TPM 版本", "2.0", HardwareCollectionStatus.Success),
            SecurityField("VBS", SecurityInfo.QueryFailed, HardwareCollectionStatus.QueryFailed));

        var merged = HardwareReport.Merge(fresh, elevated);

        Assert.False(merged.HasPermissionDenied);
        Assert.True(merged.HasCollectionFailure);
        Assert.Equal(HardwareCollectionStatus.QueryFailed, merged.FailureStatus);
        Assert.Equal(HardwarePermissionState.Granted, HardwareCollectionStatusRules.DeterminePermissionState(merged, adminGranted: true));
        Assert.Equal(HardwareCollectionState.QueryFailed, HardwareCollectionStatusRules.DetermineCollectionState(merged, adminGranted: true));
    }

    [Fact]
    public void 管理员报告为空时合并保持本地报告原样()
    {
        var fresh = MakeReport(SecurityField("TPM 版本", SecurityInfo.PermissionDenied, HardwareCollectionStatus.PermissionDenied));

        Assert.Same(fresh, HardwareReport.Merge(fresh, null));
        Assert.Same(fresh, HardwareReport.Merge(fresh, new HardwareReport([])));
    }

    [Fact]
    public void 传输载荷应携带并还原字段状态码()
    {
        var report = MakeReport(
            SecurityField("TPM 版本", "2.0", HardwareCollectionStatus.Success),
            SecurityField("TPM 状态", SecurityInfo.PermissionDenied, HardwareCollectionStatus.PermissionDenied),
            SecurityField("VBS", SecurityInfo.QueryFailed, HardwareCollectionStatus.QueryFailed));

        var payload = HardwareProbePayload.FromReport(report);
        var json = JsonSerializer.Serialize(payload);
        var roundTripped = JsonSerializer.Deserialize<HardwareProbePayload>(json)!;
        var restored = roundTripped.ToReport();

        var fields = restored.Find(HardwareReport.SecurityKey)!.Fields;
        Assert.Equal(HardwareCollectionStatus.Success, fields.Single(f => f.Name == "TPM 版本").EffectiveStatus);
        Assert.Equal(HardwareCollectionStatus.PermissionDenied, fields.Single(f => f.Name == "TPM 状态").EffectiveStatus);
        Assert.Equal(HardwareCollectionStatus.QueryFailed, fields.Single(f => f.Name == "VBS").EffectiveStatus);
        Assert.True(restored.HasPermissionDenied);
        Assert.True(restored.HasCollectionFailure);
        Assert.Equal(HardwareCollectionStatus.QueryFailed, restored.FailureStatus);
    }

    [Fact]
    public void 旧版传输载荷缺少状态字段时按文本推断状态()
    {
        const string legacyJson = """
            {"Groups":[{"Key":"security","Title":"安全与虚拟化","Fields":[
              {"Name":"TPM 版本","Value":"权限不足","Source":"old"},
              {"Name":"安全启动","Value":"已启用","Source":"old"},
              {"Name":"VBS","Value":"查询失败","Source":"old"}
            ]}]}
            """;

        var payload = JsonSerializer.Deserialize<HardwareProbePayload>(legacyJson)!;
        var report = payload.ToReport();
        var fields = report.Find(HardwareReport.SecurityKey)!.Fields;

        Assert.Equal(HardwareCollectionStatus.PermissionDenied, fields.Single(f => f.Name == "TPM 版本").EffectiveStatus);
        Assert.Equal(HardwareCollectionStatus.Success, fields.Single(f => f.Name == "安全启动").EffectiveStatus);
        Assert.Equal(HardwareCollectionStatus.QueryFailed, fields.Single(f => f.Name == "VBS").EffectiveStatus);
        Assert.True(report.HasPermissionDenied);
        Assert.True(report.HasCollectionFailure);
    }

    [Fact]
    public void 提权响应新增的状态字段应可JSON往返且保持旧字段兼容()
    {
        var response = new ElevatedResponse(false, [], null)
        {
            HardwareStatus = nameof(HardwareCollectionStatus.ComponentUnavailable),
            HardwareError = SecurityInfo.ComponentUnavailable,
        };

        var json = JsonSerializer.Serialize(response);
        var restored = JsonSerializer.Deserialize<ElevatedResponse>(json)!;

        Assert.False(restored.Success);
        Assert.Equal(nameof(HardwareCollectionStatus.ComponentUnavailable), restored.HardwareStatus);
        Assert.Equal(SecurityInfo.ComponentUnavailable, restored.HardwareError);
        Assert.Null(restored.Hardware);

        // 旧版响应 JSON（无 HardwareStatus / HardwareError）仍可反序列化。
        var legacy = JsonSerializer.Deserialize<ElevatedResponse>("""{"Success":true,"Items":[],"Error":null}""")!;
        Assert.True(legacy.Success);
        Assert.Null(legacy.HardwareStatus);
        Assert.Null(legacy.HardwareError);
        Assert.Equal(HardwareCollectionStatus.Unknown, HardwareCollectionStatusRules.Parse(legacy.HardwareStatus));
    }

    [Fact]
    public void 载荷中的未知状态字符串应回退为未知并按文本推断()
    {
        var payload = new HardwareProbePayload
        {
            Groups =
            [
                new HardwareProbeGroup
                {
                    Key = HardwareReport.SecurityKey,
                    Title = "安全与虚拟化",
                    Fields =
                    [
                        new HardwareProbeField { Name = "TPM 版本", Value = "权限不足", Source = "x", Status = "NotAStatus" },
                        new HardwareProbeField { Name = "VBS", Value = "查询失败", Source = "x", Status = null },
                    ],
                },
            ],
        };

        var fields = payload.ToReport().Find(HardwareReport.SecurityKey)!.Fields;
        Assert.Equal(HardwareCollectionStatus.PermissionDenied, fields.Single(f => f.Name == "TPM 版本").EffectiveStatus);
        Assert.Equal(HardwareCollectionStatus.QueryFailed, fields.Single(f => f.Name == "VBS").EffectiveStatus);
    }

    [Fact]
    public void 提供者在探测器抛出程序集加载异常时应降级为组件不可用报告()
    {
        const string sensitive = "Could not load file or assembly 'System.Management, Version=9.0.0.0'";
        var provider = new SnapshotHardwareInfoProvider(new FakeDetector(() => throw new FileNotFoundException(sensitive)));

        var report = provider.GetReport();

        Assert.True(report.HasCollectionFailure);
        Assert.False(report.HasPermissionDenied);
        Assert.Equal(HardwareCollectionStatus.ComponentUnavailable, report.FailureStatus);
        Assert.Equal(HardwareCollectionStatus.ComponentUnavailable, report.CollectionStatus);
        Assert.Equal(6, report.Groups.Count);
        Assert.All(
            report.Groups.SelectMany(g => g.Fields),
            f => Assert.Equal(SecurityInfo.ComponentUnavailable, f.Value));
        Assert.DoesNotContain(
            report.Groups.SelectMany(g => g.Fields),
            f => f.Value.Contains("System.Management", StringComparison.OrdinalIgnoreCase));
        Assert.Equal(HardwarePermissionState.Unavailable, HardwareCollectionStatusRules.DeterminePermissionState(report, adminGranted: false));
    }

    [Fact]
    public void 提供者在探测器抛出查询异常或权限异常时应产生对应状态且不泄露消息()
    {
        var queryProvider = new SnapshotHardwareInfoProvider(
            new FakeDetector(() => throw new InvalidOperationException("内部 WMI 异常细节")));
        var queryReport = queryProvider.GetReport();
        Assert.Equal(HardwareCollectionStatus.QueryFailed, queryReport.FailureStatus);
        Assert.All(
            queryReport.Groups.SelectMany(g => g.Fields),
            f => Assert.Equal(SecurityInfo.QueryFailed, f.Value));

        var deniedProvider = new SnapshotHardwareInfoProvider(
            new FakeDetector(() => throw new UnauthorizedAccessException("拒绝访问细节")));
        var deniedReport = deniedProvider.GetReport();
        Assert.True(deniedReport.HasPermissionDenied);
        Assert.False(deniedReport.HasCollectionFailure);
        Assert.All(
            deniedReport.Groups.SelectMany(g => g.Fields),
            f => Assert.Equal(SecurityInfo.PermissionDenied, f.Value));

        var unknownProvider = new SnapshotHardwareInfoProvider(
            new FakeDetector(() => throw new FormatException("未分类细节")));
        var unknownReport = unknownProvider.GetReport();
        Assert.Equal(HardwareCollectionStatus.Failed, unknownReport.FailureStatus);
        Assert.All(
            unknownReport.Groups.SelectMany(g => g.Fields),
            f => Assert.Equal(SecurityInfo.CollectionFailed, f.Value));
    }

    [Fact]
    public void 提供者正常探测时应保留各分组有效数据()
    {
        var provider = new SnapshotHardwareInfoProvider(
            new FakeDetector(() => MakeSnapshot(MakeSecurity())));
        var report = provider.GetReport();

        Assert.False(report.HasCollectionFailure);
        Assert.False(report.HasPermissionDenied);
        Assert.Equal("Test CPU", report.Find(HardwareReport.ProcessorKey)!.Fields.First().Value);
        Assert.Equal("16 GB", report.Find(HardwareReport.MemoryKey)!.Fields.First().Value);
        Assert.Contains("安全启动", report.Find(HardwareReport.SecurityKey)!.Fields.Select(f => f.Name));
    }

    [Fact]
    public void 权限状态与采集状态枚举应覆盖约定语义()
    {
        Assert.Equal(4, (int)HardwarePermissionState.Unavailable);
        Assert.True(Enum.IsDefined(HardwareCollectionState.Collecting));
        Assert.True(Enum.IsDefined(HardwareCollectionState.Normal));
        Assert.True(Enum.IsDefined(HardwareCollectionState.PermissionRequired));
        Assert.True(Enum.IsDefined(HardwareCollectionState.PermissionRestricted));
        Assert.True(Enum.IsDefined(HardwareCollectionState.ComponentUnavailable));
        Assert.True(Enum.IsDefined(HardwareCollectionState.QueryFailed));
        Assert.True(Enum.IsDefined(HardwareCollectionState.Failed));

        Assert.Equal(HardwareCollectionState.Collecting, HardwareCollectionStatusRules.DetermineCollectionState(null, adminGranted: false, isDetecting: true));
        Assert.Equal(HardwareCollectionState.Unknown, HardwareCollectionStatusRules.DetermineCollectionState(null, adminGranted: false));
        Assert.Equal(HardwareCollectionStatus.PermissionDenied, HardwareCollectionStatusRules.Summarize(
            MakeReport(SecurityField("TPM", SecurityInfo.PermissionDenied, HardwareCollectionStatus.PermissionDenied))));
        Assert.Equal(HardwareCollectionStatus.Success, HardwareCollectionStatusRules.Summarize(
            MakeReport(SecurityField("TPM", "2.0", HardwareCollectionStatus.Success))));
    }
}
