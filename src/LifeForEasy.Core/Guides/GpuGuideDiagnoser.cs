using LifeForEasy.Core.Hardware;

namespace LifeForEasy.Core.Guides;

/// <summary>
/// 显卡引导诊断的纯函数规则层：输入一次只读探测收集的原始证据快照，
/// 输出适配器驱动状态、厂商软件状态与按优先级排序的提醒。
/// 不触碰真实系统（不读注册表/WMI/文件系统），便于表驱动单元测试。
/// </summary>
public static class GpuGuideDiagnoser
{
    private static readonly GpuVendor[] VendorOrder =
    [
        GpuVendor.Nvidia,
        GpuVendor.Amd,
        GpuVendor.Intel,
    ];

    // ── 名称识别（多语言，仅用于分类与保守判定，不单独定厂商） ──

    private static bool IsBasicRenderDriver(string? name)
    {
        if (string.IsNullOrWhiteSpace(name))
        {
            return false;
        }

        return name.Contains("BASIC RENDER DRIVER", StringComparison.OrdinalIgnoreCase)
               || name.Contains("基本渲染驱动程序", StringComparison.Ordinal);
    }

    private static bool IsBasicDisplayAdapter(string? name)
    {
        if (string.IsNullOrWhiteSpace(name))
        {
            return false;
        }

        return name.Contains("BASIC DISPLAY", StringComparison.OrdinalIgnoreCase)
               || name.Contains("基本显示适配器", StringComparison.Ordinal);
    }

    private static bool IsRemoteDisplay(string? name)
    {
        if (string.IsNullOrWhiteSpace(name))
        {
            return false;
        }

        return name.Contains("REMOTE DISPLAY", StringComparison.OrdinalIgnoreCase)
               || name.Contains("远程桌面", StringComparison.OrdinalIgnoreCase)
               || name.Contains("REMOTE DESKTOP", StringComparison.OrdinalIgnoreCase);
    }

    private static bool IsKnownVirtualName(string? name)
    {
        if (string.IsNullOrWhiteSpace(name))
        {
            return false;
        }

        return name.Contains("VMWARE", StringComparison.OrdinalIgnoreCase)
               || name.Contains("VIRTUALBOX", StringComparison.OrdinalIgnoreCase)
               || name.Contains("VBOX", StringComparison.OrdinalIgnoreCase)
               || name.Contains("HYPER-V", StringComparison.OrdinalIgnoreCase)
               || name.Contains("QEMU", StringComparison.OrdinalIgnoreCase)
               || name.Contains("VIRTIO", StringComparison.OrdinalIgnoreCase)
               || name.Contains("BOCHS", StringComparison.OrdinalIgnoreCase)
               || name.Contains("PARALLELS", StringComparison.OrdinalIgnoreCase)
               || name.Contains("QXL", StringComparison.OrdinalIgnoreCase)
               || name.Contains("XEN", StringComparison.OrdinalIgnoreCase)
               || name.Contains("CITRIX", StringComparison.OrdinalIgnoreCase)
               || name.Contains("PARSEC VIRTUAL", StringComparison.OrdinalIgnoreCase)
               || name.Contains("IDDINDIRECT", StringComparison.OrdinalIgnoreCase)
               || name.Contains("INDIRECT DISPLAY", StringComparison.OrdinalIgnoreCase);
    }

    private static bool IsVirtualVendorId(string? pnpDeviceId)
    {
        if (string.IsNullOrWhiteSpace(pnpDeviceId))
        {
            return false;
        }

        var upper = pnpDeviceId.ToUpperInvariant();
        return upper.Contains("VEN_15AD", StringComparison.Ordinal)
               || upper.Contains("VEN_80EE", StringComparison.Ordinal)
               || upper.Contains("VEN_1AF4", StringComparison.Ordinal)
               || upper.Contains("VEN_1B36", StringComparison.Ordinal)
               || upper.Contains("VEN_1234", StringComparison.Ordinal)
               || upper.Contains("VEN_1AB8", StringComparison.Ordinal)
               || upper.Contains("VEN_1414", StringComparison.Ordinal)
               || upper.StartsWith(@"SWD\", StringComparison.OrdinalIgnoreCase);
    }

    private static bool IsVirtualByPnp(string? pnpDeviceId)
    {
        if (string.IsNullOrWhiteSpace(pnpDeviceId))
        {
            return false;
        }

        return pnpDeviceId.StartsWith(@"ROOT\DISPLAY\", StringComparison.OrdinalIgnoreCase)
               || pnpDeviceId.StartsWith(@"SWD\", StringComparison.OrdinalIgnoreCase);
    }

    private static bool IsBasicDisplayPnp(string? pnpDeviceId)
    {
        if (string.IsNullOrWhiteSpace(pnpDeviceId))
        {
            return false;
        }

        var upper = pnpDeviceId.ToUpperInvariant();
        return upper.Contains("VEN_1414", StringComparison.Ordinal)
               || upper.Contains(@"ROOT\BASICDISPLAY", StringComparison.Ordinal)
               || upper.Contains("BASICDISPLAY", StringComparison.Ordinal);
    }

    /// <summary>厂商归属：PNP 的 VEN_ 优先；无 PNP 证据时名称兜底（仅作参考，不用于定罪）。</summary>
    private static GpuVendor VendorFromPnpId(string? pnpDeviceId) => pnpDeviceId?.ToUpperInvariant() switch
    {
        null => GpuVendor.Unknown,
        var s when s.Contains("VEN_10DE", StringComparison.Ordinal) => GpuVendor.Nvidia,
        var s when s.Contains("VEN_1002", StringComparison.Ordinal) => GpuVendor.Amd,
        var s when s.Contains("VEN_8086", StringComparison.Ordinal) => GpuVendor.Intel,
        var s when s.Contains("VEN_1414", StringComparison.Ordinal) => GpuVendor.Microsoft,
        _ => GpuVendor.Unknown,
    };

    private static GpuVendor VendorFromName(string? name)
    {
        if (string.IsNullOrWhiteSpace(name))
        {
            return GpuVendor.Unknown;
        }

        var upper = name.ToUpperInvariant();
        if (upper.Contains("NVIDIA", StringComparison.Ordinal)
            || upper.Contains("GEFORCE", StringComparison.Ordinal)
            || upper.Contains("QUADRO", StringComparison.Ordinal)
            || upper.Contains("TITAN", StringComparison.Ordinal)
            || upper.Contains("RTX", StringComparison.Ordinal))
        {
            return GpuVendor.Nvidia;
        }

        if (upper.Contains("AMD", StringComparison.Ordinal)
            || upper.Contains("RADEON", StringComparison.Ordinal)
            || upper.Contains("ATI ", StringComparison.Ordinal))
        {
            return GpuVendor.Amd;
        }

        if (upper.Contains("INTEL", StringComparison.Ordinal)
            || upper.Contains("ARC", StringComparison.Ordinal)
            || upper.Contains("IRIS", StringComparison.Ordinal)
            || upper.Contains("UHD GRAPHICS", StringComparison.Ordinal)
            || upper.Contains("HD GRAPHICS", StringComparison.Ordinal)
            || upper.Contains("Xe", StringComparison.OrdinalIgnoreCase) && upper.Contains("GRAPHICS", StringComparison.Ordinal))
        {
            return GpuVendor.Intel;
        }

        if (IsBasicRenderDriver(name) || IsBasicDisplayAdapter(name) || IsRemoteDisplay(name))
        {
            return GpuVendor.Microsoft;
        }

        return GpuVendor.Unknown;
    }

    private static bool IsIntegratedName(string? name)
    {
        if (string.IsNullOrWhiteSpace(name))
        {
            return false;
        }

        var upper = name.ToUpperInvariant();
        if (upper.Contains("NVIDIA", StringComparison.Ordinal)
            || upper.Contains("GEFORCE", StringComparison.Ordinal)
            || upper.Contains("QUADRO", StringComparison.Ordinal))
        {
            return false;
        }

        var isIntel = upper.Contains("INTEL", StringComparison.Ordinal);
        var isAmd = upper.Contains("AMD", StringComparison.Ordinal) || upper.Contains("RADEON", StringComparison.Ordinal);

        if (isIntel)
        {
            // 明确的 Intel 独显命名（Arc A/B 系列、Arc Pro）：不视为集成。
            if (upper.Contains("ARC", StringComparison.Ordinal)
                && !upper.Contains("GRAPHICS", StringComparison.Ordinal))
            {
                return false;
            }

            return upper.Contains("UHD GRAPHICS", StringComparison.Ordinal)
                   || upper.Contains("HD GRAPHICS", StringComparison.Ordinal)
                   || upper.Contains("IRIS", StringComparison.Ordinal)
                   || upper.Contains("CORE ULTRA", StringComparison.Ordinal)
                   || upper.Contains("ARC(TM) GRAPHICS", StringComparison.Ordinal)
                   || upper.Contains("ARC GRAPHICS", StringComparison.Ordinal);
        }

        if (isAmd)
        {
            // AMD 核显：Radeon(TM) Graphics / Radeon Graphics / Vega Graphics。
            return upper.Contains("RADEON(TM) GRAPHICS", StringComparison.Ordinal)
                   || upper.Contains("RADEON GRAPHICS", StringComparison.Ordinal)
                   || (upper.Contains("VEGA", StringComparison.Ordinal) && upper.Contains("GRAPHICS", StringComparison.Ordinal));
        }

        return false;
    }

    private static string VendorDisplayName(GpuVendor vendor) => vendor switch
    {
        GpuVendor.Nvidia => "NVIDIA",
        GpuVendor.Amd => "AMD",
        GpuVendor.Intel => "Intel",
        GpuVendor.Microsoft => "Microsoft",
        _ => "未知厂商",
    };

    private static string ErrorCodeMeaning(int? code) => code switch
    {
        0 => "工作正常",
        1 => "设备配置不正确",
        3 => "驱动可能已损坏",
        4 => "驱动或注册表损坏",
        5 => "资源不足",
        6 => "资源不足",
        7 => "资源不足",
        8 => "资源不足",
        9 => "资源不足",
        10 => "设备无法启动",
        11 => "系统资源不足，无法启动设备",
        12 => "资源不足，无法启动设备",
        13 => "系统无法验证资源",
        14 => "设备需要重新启动才能工作",
        15 => "系统无法验证设备配置",
        16 => "系统无法识别所有资源",
        17 => "资源不足",
        18 => "需要重新安装驱动程序",
        19 => "注册表可能已损坏",
        20 => "注册表已损坏",
        21 => "系统正在移除设备",
        22 => "设备已被禁用",
        23 => "系统正在移除设备",
        24 => "设备不存在、工作不正常或未安装全部驱动程序",
        28 => "未安装驱动程序",
        31 => "Windows 无法加载此设备所需的驱动程序",
        43 => "驱动程序报告设备出现问题，Windows 已停止该设备",
        45 => "设备当前未连接到计算机",
        _ => "运行异常",
    };

    // ── 适配器分类 ────────────────────────────────────────

    /// <summary>分类单个 WMI 适配器；返回 null 表示应忽略（幽灵设备等）。</summary>
    private static Classified? ClassifyWmiAdapter(RawDisplayAdapter raw)
    {
        var name = raw.Name?.Trim() ?? string.Empty;
        var pnp = raw.PnpDeviceId;
        var code = raw.ConfigManagerErrorCode;

        // 幽灵设备（错误码 45）：忽略，不计入显卡数量。
        if (code == 45)
        {
            return null;
        }

        // 1) 软件渲染器/远程显示/已知虚拟显卡名（VMware、VirtualBox、Hyper-V、QXL 等）：
        //    NotApplicable，不参与告警。
        if (IsBasicRenderDriver(name) || IsRemoteDisplay(name) || IsKnownVirtualName(name))
        {
            return new Classified(
                new GpuAdapterDiagnosis(
                    name, GpuVendor.Unknown, pnp, Clean(raw.DriverVersion), NormalizeWmiDate(raw.DriverDate),
                    GpuDriverStatus.NotApplicable, code, raw.Status, "虚拟或软件显示适配器，无需安装厂商驱动",
                    false, true, GpuProbeSource.Wmi, null, []),
                IsBasicDisplay: false,
                IsBasicRender: IsBasicRenderDriver(name),
                IsVirtualOrSoftware: true);
        }

        // 2) Basic Display（基础显示适配器）：可能是缺驱动的真实显卡接管者，也可能是纯软件显示。
        //    必须先于虚拟 VEN 判断：Basic Display 的 PNP 可能是 VEN_1414 或 ROOT\BASICDISPLAY。
        if (IsBasicDisplayAdapter(name) || IsBasicDisplayPnp(pnp))
        {
            return new Classified(
                new GpuAdapterDiagnosis(
                    name, GpuVendor.Microsoft, pnp, Clean(raw.DriverVersion), NormalizeWmiDate(raw.DriverDate),
                    GpuDriverStatus.Unknown, code, raw.Status, "当前由 Microsoft 基本显示适配器接管，无法直接判定厂商",
                    false, false, GpuProbeSource.Wmi, null, []),
                IsBasicDisplay: true,
                IsBasicRender: false,
                IsVirtualOrSoftware: false);
        }

        // 3) 虚拟显示（VMware / VirtualBox / VirtIO / QXL 等）：NotApplicable，不参与告警。
        if (IsVirtualVendorId(pnp) || IsVirtualByPnp(pnp) || IsKnownVirtualName(name))
        {
            return new Classified(
                new GpuAdapterDiagnosis(
                    name, GpuVendor.Unknown, pnp, Clean(raw.DriverVersion), NormalizeWmiDate(raw.DriverDate),
                    GpuDriverStatus.NotApplicable, code, raw.Status, "虚拟显示适配器，无需安装厂商驱动",
                    false, true, GpuProbeSource.Wmi, null, []),
                IsBasicDisplay: false,
                IsBasicRender: false,
                IsVirtualOrSoftware: true);
        }

        // 3) 正常适配器：厂商以 PNP VEN_ 为主，名称仅兜底展示。
        var vendor = VendorFromPnpId(pnp);
        if (vendor == GpuVendor.Unknown)
        {
            vendor = VendorFromName(name);
        }

        // 无 PNP 证据的“伪厂商名”（可能被第三方串流改名）：只作 Unknown，不告警。
        var hasRealPnp = pnp is not null && pnp.StartsWith("PCI\\", StringComparison.OrdinalIgnoreCase);
        if (!hasRealPnp && vendor is GpuVendor.Nvidia or GpuVendor.Amd or GpuVendor.Intel)
        {
            vendor = GpuVendor.Unknown;
        }

        var isIntegrated = IsIntegratedName(name);
        var driverVersion = Clean(raw.DriverVersion);

        // 非三家（未知厂商）：不进 RelevantVendors、不产告警。
        if (vendor is not (GpuVendor.Nvidia or GpuVendor.Amd or GpuVendor.Intel))
        {
            return new Classified(
                new GpuAdapterDiagnosis(
                    name, GpuVendor.Unknown, pnp, driverVersion, NormalizeWmiDate(raw.DriverDate),
                    GpuDriverStatus.Unknown, code, raw.Status, "未识别的显示适配器厂商，不提供厂商驱动判断",
                    isIntegrated, false, GpuProbeSource.Wmi, null, []),
                IsBasicDisplay: false,
                IsBasicRender: false,
                IsVirtualOrSoftware: false);
        }

        GpuDriverStatus status;
        string reason;

        if (code == 28)
        {
            status = GpuDriverStatus.Missing;
            reason = "未安装显卡驱动（错误码 28）";
        }
        else if (code == 22)
        {
            status = GpuDriverStatus.Disabled;
            reason = "设备已被禁用（错误码 22）";
        }
        else if (code is not null and not 0)
        {
            status = GpuDriverStatus.Fault;
            reason = $"驱动异常（错误码 {code}：{ErrorCodeMeaning(code)}）";
        }
        else if (code is null)
        {
            status = GpuDriverStatus.Unknown;
            reason = "未能读取设备状态（错误码缺失）";
        }
        else if (raw.Status is not null && !string.Equals(raw.Status, "OK", StringComparison.OrdinalIgnoreCase))
        {
            // 状态非 OK 且错误码为 0：证据不足，保守判 Unknown（不判健康也不发缺失告警）。
            status = GpuDriverStatus.Unknown;
            reason = $"设备状态为 {raw.Status}，无法确认驱动是否正常";
        }
        else if (string.IsNullOrWhiteSpace(driverVersion))
        {
            status = GpuDriverStatus.Unknown;
            reason = "驱动版本信息缺失，无法确认驱动是否正常";
        }
        else
        {
            status = GpuDriverStatus.Healthy;
            reason = "厂商驱动已加载并工作正常";
        }

        return new Classified(
            new GpuAdapterDiagnosis(
                string.IsNullOrWhiteSpace(name) ? $"{VendorDisplayName(vendor)} 显示适配器" : name,
                vendor, pnp, driverVersion, NormalizeWmiDate(raw.DriverDate),
                status, code, raw.Status, reason,
                isIntegrated, false, GpuProbeSource.Wmi, null, []),
            IsBasicDisplay: false,
            IsBasicRender: false,
            IsVirtualOrSoftware: false);
    }

    // ── 采集聚合 ──────────────────────────────────────────

    /// <summary>
    /// 执行整机诊断。输入为原始只读证据，任何缺失/失败都折叠为 Unknown，绝不抛出异常。
    /// </summary>
    public static GpuGuideDiagnosis Diagnose(GpuProbeSnapshot snapshot, DateOnly today, bool isEvaluated = true)
    {
        ArgumentNullException.ThrowIfNull(snapshot);

        if (!isEvaluated)
        {
            return GpuGuideDiagnosis.NotEvaluated(DateTimeOffset.Now);
        }

        var failedSources = new HashSet<GpuProbeSource>(snapshot.FailedSources);
        var incompleteReasons = new List<string>();
        var wmiAvailable = snapshot.WmiOutcome == GpuProbeOutcome.Success;
        var registryAvailable = snapshot.RegistryOutcome == GpuProbeOutcome.Success
                                && snapshot.RegistryAdapters.Count > 0;

        if (!wmiAvailable)
        {
            var err = snapshot.WmiOutcome == GpuProbeOutcome.AccessDenied
                ? "WMI 读取权限不足"
                : snapshot.WmiOutcome == GpuProbeOutcome.ComponentUnavailable
                    ? "WMI 组件不可用"
                    : "WMI 查询失败";
            incompleteReasons.Add($"{err}，驱动信息可能不完整");
        }

        if (snapshot.RegistryOutcome == GpuProbeOutcome.AccessDenied)
        {
            incompleteReasons.Add("显示适配器注册表读取权限不足");
        }

        foreach (var source in failedSources)
        {
            incompleteReasons.Add($"{SourceDisplayName(source)}读取失败");
        }

        var adapters = new List<GpuAdapterDiagnosis>();

        if (wmiAvailable)
        {
            // WMI 成功：以运行态为准。
            var classified = new List<Classified>();
            foreach (var raw in snapshot.WmiAdapters)
            {
                var c = ClassifyWmiAdapter(raw);
                if (c is not null)
                {
                    classified.Add(c);
                }
            }

            adapters.AddRange(classified.Select(c => c.Adapter));

            // Basic Display 存在时：先用 PNP 佐证（Basic Display 自身的厂商 PCI ID 或 PnP 错误码 28 的厂商显示设备）；
            // 有佐证则归为对应厂商 Missing；没有佐证且已有其他厂商健康适配器时剔除残余的 Basic Display；否则保持 Unknown。
            var hasBasicDisplay = classified.Any(c => c.IsBasicDisplay);
            var hasRealVendorAdapter = classified.Any(c =>
                c.Adapter.Status == GpuDriverStatus.Healthy
                && c.Adapter.Vendor is GpuVendor.Nvidia or GpuVendor.Amd or GpuVendor.Intel);

            if (hasBasicDisplay)
            {
                var evidence = ResolveBasicDisplayEvidence(snapshot, failedSources);
                if (evidence is not null)
                {
                    (GpuVendor vendor, string? pnp, string? name) = evidence.Value;
                    // 用对应厂商的 Missing 诊断替换 Basic Display 的 Unknown。
                    adapters.RemoveAll(a => a.Status == GpuDriverStatus.Unknown && a.Vendor == GpuVendor.Microsoft);
                    adapters.Add(new GpuAdapterDiagnosis(
                        string.IsNullOrWhiteSpace(name) ? $"{VendorDisplayName(vendor)} 显示适配器" : name!,
                        vendor,
                        pnp,
                        null,
                        null,
                        GpuDriverStatus.Missing,
                        null,
                        null,
                        "检测到厂商显卡，但缺少驱动（当前由 Microsoft 基本显示适配器接管）",
                        IsIntegratedName(name),
                        false,
                        GpuProbeSource.Wmi,
                        null,
                        []));
                }
                else if (hasRealVendorAdapter)
                {
                    // 已有真实厂商适配器正常运作：Basic Display 只是残余实例，直接剔除。
                    adapters.RemoveAll(a => a.Status == GpuDriverStatus.Unknown && a.Vendor == GpuVendor.Microsoft);
                }
                else
                {
                    // 无法确认厂商：保持 Unknown（不指名厂商，不产 Critical）。
                    foreach (var a in adapters.Where(a => a.Vendor == GpuVendor.Microsoft).ToList())
                    {
                        var idx = adapters.IndexOf(a);
                        adapters[idx] = a with
                        {
                            Vendor = GpuVendor.Unknown,
                            Status = GpuDriverStatus.Unknown,
                            Reason = "仅检测到 Microsoft 基本显示适配器，无法确认显卡厂商或未安装厂商显卡",
                        };
                    }
                }
            }

            // 注册表与 WMI 不一致时不覆盖，仅作记录（可在需要时写诊断日志）。
            _ = registryAvailable;
        }
        else if (registryAvailable)
        {
            // WMI 失败：注册表只提供「已安装过驱动」的阳性证据，不产出 Missing。
            foreach (var reg in snapshot.RegistryAdapters)
            {
                var vendor = VendorFromPnpId(reg.MatchingDeviceId);
                if (vendor is not (GpuVendor.Nvidia or GpuVendor.Amd or GpuVendor.Intel))
                {
                    // 虚拟厂商或未知：忽略。
                    continue;
                }

                var providerOk = !string.IsNullOrWhiteSpace(reg.ProviderName)
                                 && !reg.ProviderName.Contains("Microsoft", StringComparison.OrdinalIgnoreCase);
                var hasVersion = !string.IsNullOrWhiteSpace(reg.DriverVersion);
                var infOk = !string.IsNullOrWhiteSpace(reg.InfPath)
                            && !reg.InfPath.Contains("basicdisplay", StringComparison.OrdinalIgnoreCase);

                var status = (providerOk && hasVersion && infOk && reg.DriverFilesPresent)
                    ? GpuDriverStatus.Healthy
                    : GpuDriverStatus.Unknown;

                adapters.Add(new GpuAdapterDiagnosis(
                    Clean(reg.DriverDesc) ?? $"{VendorDisplayName(vendor)} 显示适配器",
                    vendor,
                    null,
                    Clean(reg.DriverVersion),
                    NormalizeRegistryDate(reg.DriverDate),
                    status,
                    null,
                    null,
                    status == GpuDriverStatus.Healthy
                        ? "WMI 不可用，依据注册表记录判定厂商驱动已安装（可能不含运行状态异常码）"
                        : "WMI 不可用，注册表证据不足，无法确认驱动状态",
                    IsIntegratedName(reg.DriverDesc),
                    false,
                    GpuProbeSource.Registry,
                    reg.SubKeyName,
                    []));
            }

            if (snapshot.WmiOutcome == GpuProbeOutcome.AccessDenied)
            {
                failedSources.Add(GpuProbeSource.Wmi);
            }
        }
        else
        {
            incompleteReasons.Add("WMI 与注册表均不可用，无法读取显示适配器状态");
        }

        // 幽灵/虚拟/软件适配器不算有效适配器，过滤出“相关厂商”。
        var relevantVendors = adapters
            .Where(a => a.HasVendorGuide && a.Status != GpuDriverStatus.NotApplicable)
            .Select(a => a.Vendor)
            .Distinct()
            .OrderBy(v => Array.IndexOf(VendorOrder, v))
            .ToArray();

        // 每个相关厂商的组件检查。
        var components = new List<GpuComponentCheck>();
        foreach (var vendor in relevantVendors)
        {
            foreach (var kind in GpuSoftwareRuleTable.KindsForVendor(vendor))
            {
                components.Add(CheckSoftware(kind, snapshot, failedSources));
            }
        }

        // Intel 老核显保守策略：IGS / Arc Control / GCC 三代软件与硬件代际强相关，
        // 老核显三者全缺时不判 Missing（避免误报“未安装”），只在 Intel 引导内容中给出可选入口。
        if (relevantVendors.Contains(GpuVendor.Intel))
        {
            var intelAdapters = adapters
                .Where(a => a.Vendor == GpuVendor.Intel && a.Status != GpuDriverStatus.NotApplicable)
                .ToList();
            var intelHealthy = intelAdapters.Count > 0 && intelAdapters.All(a => a.Status == GpuDriverStatus.Healthy);
            if (intelHealthy && !IsModernIntelPlatform(intelAdapters.Select(a => a.Name)))
            {
                for (var i = 0; i < components.Count; i++)
                {
                    var c = components[i];
                    if (c.Vendor == GpuVendor.Intel
                        && c.Kind is GpuSoftwareKind.IntelGraphicsSoftware
                            or GpuSoftwareKind.IntelArcControl
                            or GpuSoftwareKind.IntelGraphicsCommandCenter
                        && c.State == GpuComponentState.Missing)
                    {
                        components[i] = c with { State = GpuComponentState.Unknown };
                    }
                }
            }
        }

        // ── 提醒生成（严格按 4.4 优先级） ────────────────────
        var notices = new List<GpuNotice>();

        // P0 驱动类：每家厂商聚合为一条最高优先级提醒。
        foreach (var vendor in relevantVendors)
        {
            var vendorAdapters = adapters
                .Where(a => a.Vendor == vendor && a.Status != GpuDriverStatus.NotApplicable)
                .ToList();
            var driverNotice = BuildDriverNotice(vendor, vendorAdapters);
            if (driverNotice is not null)
            {
                notices.Add(driverNotice);
            }
        }

        // 软件类：仅当该厂商驱动健康且全部适用软件缺失时才告警。
        foreach (var vendor in relevantVendors)
        {
            var vendorAdapters = adapters
                .Where(a => a.Vendor == vendor && a.Status != GpuDriverStatus.NotApplicable)
                .ToList();
            if (vendorAdapters.Count == 0 || vendorAdapters.Any(a => a.Status != GpuDriverStatus.Healthy))
            {
                // 驱动非健康：只保留更高优先级的驱动提醒，不叠加软件缺失。
                continue;
            }

            notices.AddRange(BuildSoftwareNotices(vendor, vendorAdapters, components));
        }

        // 检测不完整（Info 级，不制造恐慌）。
        if (incompleteReasons.Count > 0 || adapters.Any(a => a.Status == GpuDriverStatus.Unknown))
        {
            var detail = incompleteReasons.Count > 0
                ? string.Join("；", incompleteReasons.Distinct()) + "。驱动与软件状态可能不完整，可在引导中按需手动核对。"
                : "部分适配器无法确认驱动状态，驱动与软件检测结果仅供参考。";
            notices.Add(new GpuNotice(
                GpuNoticeKind.DetectionIncomplete,
                GpuNoticeSeverity.Info,
                null,
                null,
                "部分硬件检测信息无法确认",
                detail,
                null));
        }

        // 没有任何可引导的厂商适配器：按来源可用性分别给出 Info 说明，绝不产厂商缺失告警。
        if (relevantVendors.Length == 0)
        {
            var hasVirtual = adapters.Any(a => a.IsVirtual);
            var hasUnknownVendor = adapters.Any(a => a.Status == GpuDriverStatus.Unknown);
            if (hasVirtual && !hasUnknownVendor)
            {
                notices.Add(new GpuNotice(
                    GpuNoticeKind.NoGpuOrVirtual,
                    GpuNoticeSeverity.Info,
                    null,
                    null,
                    "当前为虚拟显示适配器或未检测到显示适配器",
                    "当前系统仅使用虚拟/软件显示适配器，无需安装 NVIDIA、AMD 或 Intel 显卡驱动。",
                    null));
            }
            else if (hasUnknownVendor)
            {
                // Basic Display 无厂商佐证，或 PCI 厂商不在三家内：只说明无法识别，不指名厂商。
                notices.Add(new GpuNotice(
                    GpuNoticeKind.NoGpuOrVirtual,
                    GpuNoticeSeverity.Info,
                    null,
                    null,
                    "无法识别显卡厂商或未检测到厂商显卡",
                    "未检测到可识别的 NVIDIA、AMD 或 Intel 显卡（可能是仅存在 Microsoft 基本显示适配器，或当前为虚拟/远程会话），本页不提供厂商驱动判断。",
                    null));
            }
            else if ((wmiAvailable && !snapshot.WmiAdapters.Any(a => a.ConfigManagerErrorCode != 45))
                     || (!wmiAvailable && registryAvailable))
            {
                notices.Add(new GpuNotice(
                    GpuNoticeKind.NoGpuOrVirtual,
                    GpuNoticeSeverity.Info,
                    null,
                    null,
                    "未检测到显卡",
                    "未检测到 NVIDIA、AMD 或 Intel 显卡，无需安装厂商驱动。",
                    null));
            }
        }

        // 排序：严重级别降序；同级按 Kind 固定顺序（驱动类先于软件类）。
        notices = notices
            .OrderByDescending(n => n.Severity)
            .ThenBy(n => KindOrder(n.Kind))
            .ToList();

        var confidence = DetermineConfidence(wmiAvailable, registryAvailable, snapshot, failedSources);
        var incompleteReason = incompleteReasons.Count > 0 ? string.Join("；", incompleteReasons.Distinct()) : null;

        _ = today;
        return new GpuGuideDiagnosis(
            adapters,
            components,
            notices,
            relevantVendors,
            true,
            confidence,
            incompleteReason,
            DateTimeOffset.Now);
    }

    private static (GpuVendor Vendor, string? Pnp, string? Name)? ResolveBasicDisplayEvidence(
        GpuProbeSnapshot snapshot, HashSet<GpuProbeSource> failedSources)
    {
        // 路径 A：Basic Display 自身的 PNP 是厂商 PCI ID。
        foreach (var raw in snapshot.WmiAdapters.Where(a => IsBasicDisplayAdapter(a.Name)))
        {
            var vendor = VendorFromPnpId(raw.PnpDeviceId);
            if (vendor is GpuVendor.Nvidia or GpuVendor.Amd or GpuVendor.Intel)
            {
                return (vendor, raw.PnpDeviceId, raw.Name);
            }
        }

        // 路径 B：Win32_PnPEntity 中错误码 28 的厂商 PCI 显示设备（未知设备 / 视频控制器）。
        foreach (var dev in snapshot.UninstalledPnpDevices)
        {
            if (dev.ConfigManagerErrorCode != 28)
            {
                continue;
            }

            var vendor = VendorFromPnpId(dev.PnpDeviceId);
            if (vendor is not (GpuVendor.Nvidia or GpuVendor.Amd or GpuVendor.Intel))
            {
                continue;
            }

            // 辅助查询只取错误码 28 的设备；结合设备名称确认是显示设备，避免把同厂商的其它 PCI 设备当成显卡。
            if (!LooksLikeDisplayDevice(dev.Name))
            {
                continue;
            }

            return (vendor, dev.PnpDeviceId, dev.Name);
        }

        _ = failedSources;
        return null;
    }

    private static bool LooksLikeDisplayDevice(string? name)
    {
        if (string.IsNullOrWhiteSpace(name))
        {
            return false;
        }

        return name.Contains("视频控制器", StringComparison.OrdinalIgnoreCase)
               || name.Contains("VGA", StringComparison.OrdinalIgnoreCase)
               || name.Contains("DISPLAY", StringComparison.OrdinalIgnoreCase)
               || name.Contains("3D", StringComparison.OrdinalIgnoreCase)
               || name.Contains("显卡", StringComparison.Ordinal)
               || name.Contains("GPU", StringComparison.OrdinalIgnoreCase)
               || name.Contains("GEFORCE", StringComparison.OrdinalIgnoreCase)
               || name.Contains("RADEON", StringComparison.OrdinalIgnoreCase)
               || name.Contains("ARC", StringComparison.OrdinalIgnoreCase)
               || name.Contains("GRAPHICS", StringComparison.OrdinalIgnoreCase);
    }

    private static GpuNotice? BuildDriverNotice(GpuVendor vendor, List<GpuAdapterDiagnosis> adapters)
    {
        if (adapters.Count == 0)
        {
            return null;
        }

        // 聚合优先级：Missing > Fault > Disabled > Unknown > Healthy。
        var worst = adapters
            .OrderByDescending(a => StatusPriority(a.Status))
            .First();
        var affected = adapters.Where(a => a.Status == worst.Status).ToList();
        var name = VendorDisplayName(vendor);
        var driverUrl = GpuSoftwareRuleTable.DriverDownloadUrl(vendor);
        var secondary = GpuSoftwareRuleTable.DriverDownloadUrlSecondary(vendor);

        switch (worst.Status)
        {
            case GpuDriverStatus.Missing:
            {
                var code = worst.ConfigManagerErrorCode;
                var detail = code == 28
                    ? $"检测到 {name} 显卡，但未安装显卡驱动（错误码 28）。请从官方渠道安装 {name} 显卡驱动；笔记本优先使用 OEM 厂商提供的驱动。"
                    : $"检测到 {name} 显卡，但当前由 Microsoft 基本显示适配器接管（未安装厂商驱动）。请从官方渠道安装 {name} 显卡驱动；笔记本优先使用 OEM 厂商提供的驱动。";
                if (secondary is not null)
                {
                    detail += vendor switch
                    {
                        GpuVendor.Nvidia => "也可安装 NVIDIA App 自动识别并更新驱动。",
                        GpuVendor.Amd => "也可从 AMD Software: Adrenalin Edition 产品页了解并下载一体包。",
                        GpuVendor.Intel => "也可从 Microsoft Store 安装 Intel Graphics Software。",
                        _ => string.Empty,
                    };
                }

                detail += "驱动恢复后如仍缺少管理软件，可使用本页提供的官方入口安装。";
                return new GpuNotice(
                    GpuNoticeKind.DriverMissing,
                    GpuNoticeSeverity.Critical,
                    vendor,
                    null,
                    $"{name} 显卡驱动未安装",
                    detail,
                    driverUrl,
                    secondary);
            }
            case GpuDriverStatus.Fault:
            {
                var code = worst.ConfigManagerErrorCode;
                var reason = code is not null ? $"错误码 {code}：{ErrorCodeMeaning(code)}" : worst.Reason;
                var detail = $"{name} 显卡驱动异常（{reason}）。建议通过官方渠道更新或重新安装显卡驱动；若问题持续，先重启再检查；笔记本优先使用 OEM 厂商提供的驱动。";
                return new GpuNotice(
                    GpuNoticeKind.DriverFault,
                    GpuNoticeSeverity.Warning,
                    vendor,
                    null,
                    $"{name} 显卡驱动异常",
                    detail,
                    driverUrl,
                    secondary);
            }
            case GpuDriverStatus.Disabled:
            {
                var detail = $"{name} 显卡已被禁用（错误码 22），这不是缺少驱动。若需要使用该显卡，请到“设备管理器 → 显示适配器”中启用；若为省电或独显直连模式下的正常停用，可忽略本提醒。";
                return new GpuNotice(
                    GpuNoticeKind.DriverDisabled,
                    GpuNoticeSeverity.Warning,
                    vendor,
                    null,
                    $"{name} 显卡已被禁用",
                    detail,
                    null);
            }
            default:
                return null;
        }
    }

    private static IEnumerable<GpuNotice> BuildSoftwareNotices(
        GpuVendor vendor,
        List<GpuAdapterDiagnosis> adapters,
        List<GpuComponentCheck> components)
    {
        var vendorComponents = components.Where(c => c.Vendor == vendor).ToList();
        var result = new List<GpuNotice>();
        if (vendorComponents.Count == 0)
        {
            return result;
        }

        switch (vendor)
        {
            case GpuVendor.Nvidia:
            {
                var app = Find(vendorComponents, GpuSoftwareKind.NvidiaApp);
                var panel = Find(vendorComponents, GpuSoftwareKind.NvidiaControlPanel);
                var gfe = Find(vendorComponents, GpuSoftwareKind.NvidiaGeForceExperience);

                var hasAnyCurrent = app.State == GpuComponentState.Present || panel.State == GpuComponentState.Present;
                if (hasAnyCurrent)
                {
                    // 仅当有 NVIDIA Control Panel 而无 NVIDIA App 时给一条信息级建议。
                    if (panel.State == GpuComponentState.Present && app.State == GpuComponentState.Missing)
                    {
                        result.Add(new GpuNotice(
                            GpuNoticeKind.SoftwareRecommended,
                            GpuNoticeSeverity.Recommendation,
                            vendor,
                            GpuSoftwareKind.NvidiaApp,
                            "可安装 NVIDIA App 统一管理驱动与图形设置",
                            "已检测到 NVIDIA Control Panel。安装 NVIDIA App 可自动更新驱动并统一管理图形设置，与现有控制面板不冲突。",
                            GpuSoftwareRuleTable.NvidiaAppUrl,
                            null));
                    }

                    return result;
                }

                // 旧版 GeForce Experience 在场、新版缺失：建议升级，不算缺失。
                if (gfe.State == GpuComponentState.Present)
                {
                    result.Add(new GpuNotice(
                        GpuNoticeKind.SoftwareOutdated,
                        GpuNoticeSeverity.Recommendation,
                        vendor,
                        GpuSoftwareKind.NvidiaGeForceExperience,
                        "检测到旧版 GeForce Experience，建议升级至 NVIDIA App",
                        "GeForce Experience 已被 NVIDIA App 取代。安装 NVIDIA App 可获得驱动更新与图形设置统一入口；装好后无需保留旧版。",
                        GpuSoftwareRuleTable.NvidiaAppUrl,
                        null));
                    return result;
                }

                // 两者都确认缺失 → P1；任一状态未知 → 不告警。
                if (app.State == GpuComponentState.Missing && panel.State == GpuComponentState.Missing)
                {
                    result.Add(new GpuNotice(
                        GpuNoticeKind.SoftwareMissing,
                        GpuNoticeSeverity.Warning,
                        vendor,
                        GpuSoftwareKind.NvidiaApp,
                        "缺少 NVIDIA 显卡管理软件（NVIDIA App / NVIDIA Control Panel）",
                        "NVIDIA 显卡驱动正常，但未检测到 NVIDIA App 与 NVIDIA Control Panel。NVIDIA App 可自动更新驱动并提供图形设置入口；NVIDIA Control Panel 用于调整 3D 设置、显示颜色等。",
                        GpuSoftwareRuleTable.NvidiaAppUrl,
                        GpuSoftwareRuleTable.NvidiaControlPanelUrl));
                }

                return result;
            }
            case GpuVendor.Amd:
            {
                var adrenalin = Find(vendorComponents, GpuSoftwareKind.AmdAdrenalin);
                var catalyst = Find(vendorComponents, GpuSoftwareKind.AmdCatalystControlCenter);

                if (adrenalin.State == GpuComponentState.Present)
                {
                    return result;
                }

                if (adrenalin.State == GpuComponentState.Missing && catalyst.State == GpuComponentState.Present)
                {
                    result.Add(new GpuNotice(
                        GpuNoticeKind.SoftwareOutdated,
                        GpuNoticeSeverity.Recommendation,
                        vendor,
                        GpuSoftwareKind.AmdCatalystControlCenter,
                        "检测到旧版 AMD Catalyst 控制中心，建议改用 AMD Software: Adrenalin Edition",
                        "旧版 Catalyst 已停止更新。请通过 AMD 官方驱动下载页获取 Adrenalin 一体包（含驱动与控制面板）。",
                        GpuSoftwareRuleTable.AmdDriverUrl,
                        GpuSoftwareRuleTable.AmdAdrenalinUrl));
                    return result;
                }

                if (adrenalin.State == GpuComponentState.Missing)
                {
                    result.Add(new GpuNotice(
                        GpuNoticeKind.SoftwareMissing,
                        GpuNoticeSeverity.Warning,
                        vendor,
                        GpuSoftwareKind.AmdAdrenalin,
                        "缺少 AMD Software: Adrenalin Edition 控制面板",
                        "AMD 显卡驱动正常，但未检测到 AMD Software: Adrenalin Edition 控制面板（RadeonSoftware.exe）。请从 AMD 官方驱动下载页按产品类型与型号选择 Adrenalin 一体包重新安装。",
                        GpuSoftwareRuleTable.AmdDriverUrl,
                        GpuSoftwareRuleTable.AmdAdrenalinUrl));
                }

                return result;
            }
            case GpuVendor.Intel:
            {
                var igs = Find(vendorComponents, GpuSoftwareKind.IntelGraphicsSoftware);
                var arc = Find(vendorComponents, GpuSoftwareKind.IntelArcControl);
                var gcc = Find(vendorComponents, GpuSoftwareKind.IntelGraphicsCommandCenter);

                // 三者任一 Present 即视为有图形管理软件。
                if (igs.State == GpuComponentState.Present
                    || arc.State == GpuComponentState.Present
                    || gcc.State == GpuComponentState.Present)
                {
                    if (arc.State == GpuComponentState.Present && igs.State != GpuComponentState.Present)
                    {
                        result.Add(new GpuNotice(
                            GpuNoticeKind.SoftwareOutdated,
                            GpuNoticeSeverity.Recommendation,
                            vendor,
                            GpuSoftwareKind.IntelArcControl,
                            "检测到旧版 Intel Arc Control，新驱动已改用 Intel Graphics Software",
                            "Intel Arc Control 已被 Intel Graphics Software（IGS）取代。更新 Intel 显卡驱动通常会自动安装 IGS，也可从 Microsoft Store 手动安装。",
                            GpuSoftwareRuleTable.IntelDownloadCenterUrl,
                            GpuSoftwareRuleTable.IntelIgsStoreUrl));
                    }

                    return result;
                }

                // 部分状态未知 → 证据不足，不告警。
                if (igs.State == GpuComponentState.Unknown
                    || arc.State == GpuComponentState.Unknown
                    || gcc.State == GpuComponentState.Unknown)
                {
                    return result;
                }

                // 只有较新平台且三者全缺才告警；老核显保守不告警。
                // 若 DSA（可选更新助手）在场，说明 Intel 管理生态已有入口，降级为不告警缺失。
                var dsa = Find(vendorComponents, GpuSoftwareKind.IntelDriverSupportAssistant);
                if (dsa.State != GpuComponentState.Present && IsModernIntelPlatform(adapters.Select(a => a.Name)))
                {
                    result.Add(new GpuNotice(
                        GpuNoticeKind.SoftwareMissing,
                        GpuNoticeSeverity.Warning,
                        vendor,
                        GpuSoftwareKind.IntelGraphicsSoftware,
                        "缺少 Intel 显卡软件（Intel Graphics Software）",
                        "检测到较新的 Intel 显卡且驱动正常，但未检测到 Intel Graphics Software、Arc Control 或 Graphics Command Center。请从 Intel 下载中心安装对应显卡驱动（IGS 随新驱动安装），或从 Microsoft Store 安装 Intel Graphics Software。",
                        GpuSoftwareRuleTable.IntelDownloadCenterUrl,
                        GpuSoftwareRuleTable.IntelIgsStoreUrl));
                }

                return result;
            }
            default:
                return result;
        }
    }

    private static bool IsModernIntelPlatform(IEnumerable<string> adapterNames)
    {
        foreach (var raw in adapterNames)
        {
            if (string.IsNullOrWhiteSpace(raw))
            {
                continue;
            }

            var name = raw.ToUpperInvariant();
            // 明确是老核显命名：保守不告警。
            if (name.Contains("HD GRAPHICS", StringComparison.Ordinal)
                || name.Contains("UHD GRAPHICS", StringComparison.Ordinal))
            {
                return false;
            }

            if (name.Contains("ARC", StringComparison.Ordinal)
                || name.Contains("IRIS", StringComparison.Ordinal)
                || name.Contains("CORE ULTRA", StringComparison.Ordinal)
                || name.Contains("XE", StringComparison.Ordinal))
            {
                return true;
            }
        }

        return false;
    }

    private static GpuComponentCheck Find(List<GpuComponentCheck> components, GpuSoftwareKind kind)
        => components.First(c => c.Kind == kind);

    private static int StatusPriority(GpuDriverStatus status) => status switch
    {
        GpuDriverStatus.Missing => 5,
        GpuDriverStatus.Fault => 4,
        GpuDriverStatus.Disabled => 3,
        GpuDriverStatus.Unknown => 2,
        GpuDriverStatus.Healthy => 1,
        _ => 0,
    };

    private static int KindOrder(GpuNoticeKind kind) => kind switch
    {
        GpuNoticeKind.DriverMissing => 0,
        GpuNoticeKind.DriverFault => 1,
        GpuNoticeKind.DriverDisabled => 2,
        GpuNoticeKind.SoftwareMissing => 3,
        GpuNoticeKind.SoftwareOutdated => 4,
        GpuNoticeKind.SoftwareRecommended => 5,
        GpuNoticeKind.DetectionIncomplete => 6,
        GpuNoticeKind.NoGpuOrVirtual => 7,
        GpuNoticeKind.LicenseNotGranted => 8,
        _ => 9,
    };

    // ── 软件阳性证据判定 ──────────────────────────────────

    private static GpuComponentCheck CheckSoftware(
        GpuSoftwareKind kind, GpuProbeSnapshot snapshot, HashSet<GpuProbeSource> failedSources)
    {
        var descriptor = GpuSoftwareRuleTable.Get(kind);
        var evidence = new List<GpuProbeSource>();
        var failures = new HashSet<GpuProbeSource>();
        string? version = null;
        GpuProbeSource? strongest = null;

        void Hit(GpuProbeSource source, string? ver = null)
        {
            if (!evidence.Contains(source))
            {
                evidence.Add(source);
            }

            if (version is null && !string.IsNullOrWhiteSpace(ver))
            {
                version = ver;
            }

            if (strongest is null || SourceStrength(source) > SourceStrength(strongest.Value))
            {
                strongest = source;
            }
        }

        var uninstallFailed = snapshot.FailedSources.Contains(GpuProbeSource.UninstallRegistry);
        var fileFailed = snapshot.FailedSources.Contains(GpuProbeSource.FileSystem);
        var appModelFailed = snapshot.FailedSources.Contains(GpuProbeSource.AppModelRepository);
        var startMenuFailed = snapshot.FailedSources.Contains(GpuProbeSource.StartMenu);

        // 1) 卸载键证据（三处合并）。
        foreach (var entry in snapshot.UninstallEntries)
        {
            if (MatchesUninstall(kind, entry))
            {
                Hit(GpuProbeSource.UninstallRegistry, entry.DisplayVersion);
            }
        }

        // 2) 固定目录/主程序证据。
        foreach (var path in snapshot.ExistingPaths)
        {
            if (MatchesPath(kind, path))
            {
                Hit(GpuProbeSource.FileSystem);
            }
        }

        // 3) AppModel 包注册 / 状态目录。
        foreach (var family in snapshot.AppxPackageFamilies)
        {
            if (MatchesPackage(kind, family))
            {
                Hit(GpuProbeSource.AppModelRepository);
            }
        }

        foreach (var root in snapshot.PackageRootFolders)
        {
            if (MatchesPackage(kind, root))
            {
                Hit(GpuProbeSource.AppModelRepository);
            }
        }

        // 4) 开始菜单快捷方式名。
        foreach (var shortcut in snapshot.StartMenuShortcutNames)
        {
            if (MatchesShortcut(kind, shortcut))
            {
                Hit(GpuProbeSource.StartMenu);
            }
        }

        // 阳性证据 → Present（任一来源可靠命中即可）。
        if (evidence.Count > 0)
        {
            return new GpuComponentCheck(
                kind,
                descriptor.Vendor,
                descriptor.Role,
                descriptor.DisplayName,
                GpuComponentState.Present,
                version,
                strongest,
                evidence.OrderBy(s => (int)s).ToList(),
                failedSources.OrderBy(s => (int)s).ToList(),
                descriptor.OfficialUrl,
                descriptor.SecondaryUrl,
                descriptor.IsOptional,
                descriptor.IsLegacy);
        }

        // 无阳性证据：看是否有适用来源失败。
        var applicableSources = ApplicableSources(kind);
        foreach (var source in applicableSources)
        {
            if (failedSources.Contains(source) || IsSourceFailedByDefault(kind, source, snapshot))
            {
                failures.Add(source);
            }
        }

        // 进一步细化适用来源失败：
        // - 卸载键三处任一失败都会进 FailedSources（UninstallRegistry）；
        // - 固定目录读取失败 → FileSystem；
        // - AppModel 读取失败 → AppModelRepository（NVIDIA App / AMD 不适用 AppModel）；
        // - 开始菜单读取失败 → StartMenu。
        _ = uninstallFailed;
        _ = fileFailed;
        _ = appModelFailed;
        _ = startMenuFailed;

        if (failures.Count > 0)
        {
            return new GpuComponentCheck(
                kind,
                descriptor.Vendor,
                descriptor.Role,
                descriptor.DisplayName,
                GpuComponentState.Unknown,
                null,
                null,
                [],
                failures.OrderBy(s => (int)s).ToList(),
                descriptor.OfficialUrl,
                descriptor.SecondaryUrl,
                descriptor.IsOptional,
                descriptor.IsLegacy);
        }

        return new GpuComponentCheck(
            kind,
            descriptor.Vendor,
            descriptor.Role,
            descriptor.DisplayName,
            GpuComponentState.Missing,
            null,
            null,
            [],
            [],
            descriptor.OfficialUrl,
            descriptor.SecondaryUrl,
            descriptor.IsOptional,
            descriptor.IsLegacy);
    }

    private static bool IsSourceFailedByDefault(
        GpuSoftwareKind kind, GpuProbeSource source, GpuProbeSnapshot snapshot)
    {
        _ = kind;
        _ = source;
        _ = snapshot;
        return false;
    }

    /// <summary>每种软件实际适用的来源集合（Missing 判定只要求这些来源全部成功）。</summary>
    private static IReadOnlyList<GpuProbeSource> ApplicableSources(GpuSoftwareKind kind) => kind switch
    {
        // 卸载键 + 固定目录 + 开始菜单（NVIDIA App 无 UWP 包注册来源）。
        GpuSoftwareKind.NvidiaApp =>
        [
            GpuProbeSource.UninstallRegistry,
            GpuProbeSource.FileSystem,
            GpuProbeSource.StartMenu,
        ],
        // 卸载键 + 固定目录（旧内置）+ 开始菜单 + AppModel（Store 包）。
        GpuSoftwareKind.NvidiaControlPanel =>
        [
            GpuProbeSource.UninstallRegistry,
            GpuProbeSource.FileSystem,
            GpuProbeSource.StartMenu,
            GpuProbeSource.AppModelRepository,
        ],
        GpuSoftwareKind.NvidiaGeForceExperience =>
        [
            GpuProbeSource.UninstallRegistry,
            GpuProbeSource.FileSystem,
            GpuProbeSource.StartMenu,
        ],
        // AMD：卸载键 + 固定目录 + 开始菜单；AppModel 不适用。
        GpuSoftwareKind.AmdAdrenalin =>
        [
            GpuProbeSource.UninstallRegistry,
            GpuProbeSource.FileSystem,
            GpuProbeSource.StartMenu,
        ],
        GpuSoftwareKind.AmdCatalystControlCenter =>
        [
            GpuProbeSource.UninstallRegistry,
            GpuProbeSource.FileSystem,
        ],
        // Intel IGS / Arc Control：卸载键 + 固定目录 + 开始菜单；IGS 另有 AppModel 包族。
        GpuSoftwareKind.IntelGraphicsSoftware =>
        [
            GpuProbeSource.UninstallRegistry,
            GpuProbeSource.FileSystem,
            GpuProbeSource.StartMenu,
            GpuProbeSource.AppModelRepository,
        ],
        GpuSoftwareKind.IntelArcControl =>
        [
            GpuProbeSource.UninstallRegistry,
            GpuProbeSource.FileSystem,
            GpuProbeSource.StartMenu,
        ],
        GpuSoftwareKind.IntelGraphicsCommandCenter =>
        [
            GpuProbeSource.AppModelRepository,
            GpuProbeSource.UninstallRegistry,
            GpuProbeSource.StartMenu,
        ],
        GpuSoftwareKind.IntelDriverSupportAssistant =>
        [
            GpuProbeSource.UninstallRegistry,
            GpuProbeSource.FileSystem,
        ],
        _ => [],
    };

    private static int SourceStrength(GpuProbeSource source) => source switch
    {
        GpuProbeSource.UninstallRegistry => 5,
        GpuProbeSource.FileSystem => 4,
        GpuProbeSource.AppModelRepository => 3,
        GpuProbeSource.StartMenu => 2,
        GpuProbeSource.Wmi => 1,
        GpuProbeSource.Registry => 1,
        _ => 0,
    };

    private static bool MatchesUninstall(GpuSoftwareKind kind, InstalledSoftwareEntry entry)
    {
        var display = entry.DisplayName?.Trim() ?? string.Empty;
        var publisher = entry.Publisher?.Trim() ?? string.Empty;
        var location = entry.InstallLocation?.Trim() ?? string.Empty;

        switch (kind)
        {
            case GpuSoftwareKind.NvidiaApp:
                if (display.Equals("NVIDIA App", StringComparison.OrdinalIgnoreCase))
                {
                    return true;
                }

                return display.Contains("NVIDIA App", StringComparison.OrdinalIgnoreCase)
                       && publisher.Contains("NVIDIA", StringComparison.OrdinalIgnoreCase);

            case GpuSoftwareKind.NvidiaControlPanel:
                return display.Equals("NVIDIA Control Panel", StringComparison.OrdinalIgnoreCase)
                       && publisher.Contains("NVIDIA", StringComparison.OrdinalIgnoreCase);

            case GpuSoftwareKind.NvidiaGeForceExperience:
                return (display.Equals("NVIDIA GeForce Experience", StringComparison.OrdinalIgnoreCase)
                        || display.Contains("GeForce Experience", StringComparison.OrdinalIgnoreCase))
                       && publisher.Contains("NVIDIA", StringComparison.OrdinalIgnoreCase);

            case GpuSoftwareKind.AmdAdrenalin:
                return IsAmdAdrenalinDisplay(display)
                       && publisher.Contains("Advanced Micro Devices", StringComparison.OrdinalIgnoreCase);

            case GpuSoftwareKind.AmdCatalystControlCenter:
                return display.Contains("Catalyst Control Center", StringComparison.OrdinalIgnoreCase)
                       || location.Contains(@"ATI Technologies\ATI.ACE", StringComparison.OrdinalIgnoreCase);

            case GpuSoftwareKind.IntelGraphicsSoftware:
                return (display.Contains("Intel Graphics Software", StringComparison.OrdinalIgnoreCase)
                        || display.Contains("Intel® Graphics Software", StringComparison.OrdinalIgnoreCase))
                       && publisher.Contains("Intel", StringComparison.OrdinalIgnoreCase);

            case GpuSoftwareKind.IntelArcControl:
                return (display.Equals("Intel Arc Control", StringComparison.OrdinalIgnoreCase)
                        || display.Contains("Arc™ Control", StringComparison.OrdinalIgnoreCase)
                        || display.Contains("Arc Control", StringComparison.OrdinalIgnoreCase))
                       && publisher.Contains("Intel", StringComparison.OrdinalIgnoreCase);

            case GpuSoftwareKind.IntelGraphicsCommandCenter:
                return display.Contains("Graphics Command Center", StringComparison.OrdinalIgnoreCase)
                       && publisher.Contains("Intel", StringComparison.OrdinalIgnoreCase);

            case GpuSoftwareKind.IntelDriverSupportAssistant:
                return (display.Contains("Driver & Support Assistant", StringComparison.OrdinalIgnoreCase)
                        || display.Contains("Driver and Support Assistant", StringComparison.OrdinalIgnoreCase))
                       && publisher.Contains("Intel", StringComparison.OrdinalIgnoreCase);

            default:
                return false;
        }
    }

    /// <summary>AMD Adrenalin 面板本体判定：排除安装器、DVR、Settings、Install Manager、芯片组等。</summary>
    public static bool IsAmdAdrenalinDisplay(string displayName)
    {
        if (string.IsNullOrWhiteSpace(displayName))
        {
            return false;
        }

        var name = displayName.Trim();

        // 排除项优先：这些都不是面板本体。
        string[] exclusions =
        [
            "AMD DVR",
            "AMD Settings",
            "AMD Install Manager",
            "AMD Software Installer",
            "AMDSoftwareInstaller",
            "AMDInstallManager",
            "AMD WVR",
            "AMD Chipset",
            "AMD_Chipset",
            "AMD User Experience",
            "AMD Catalyst Install Manager",
            "AMD Crash Defender",
            "AMD External Events",
            "AMD Noise Suppression",
            "AMD Privacy View",
        ];
        foreach (var ex in exclusions)
        {
            if (name.Contains(ex, StringComparison.OrdinalIgnoreCase))
            {
                return false;
            }
        }

        return name.Equals("AMD Software", StringComparison.OrdinalIgnoreCase)
               || name.Contains("AMD Software: Adrenalin Edition", StringComparison.OrdinalIgnoreCase)
               || name.Contains("AMD Software: PRO Edition", StringComparison.OrdinalIgnoreCase)
               || (name.StartsWith("AMD Software", StringComparison.OrdinalIgnoreCase)
                   && name.Contains("Adrenalin", StringComparison.OrdinalIgnoreCase));
    }

    private static bool MatchesPath(GpuSoftwareKind kind, string rawPath)
    {
        if (string.IsNullOrWhiteSpace(rawPath))
        {
            return false;
        }

        var path = rawPath.Replace('/', '\\');

        // 安装器/管理器/清理工具不是面板本体。
        if (path.Contains("AMDSoftwareInstaller", StringComparison.OrdinalIgnoreCase)
            || path.Contains("AMDInstallManager", StringComparison.OrdinalIgnoreCase)
            || path.Contains("AMDCleanupUtility", StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        return kind switch
        {
            GpuSoftwareKind.NvidiaApp =>
                path.Contains(@"NVIDIA Corporation\NVIDIA App", StringComparison.OrdinalIgnoreCase)
                && path.EndsWith(".exe", StringComparison.OrdinalIgnoreCase),
            GpuSoftwareKind.NvidiaControlPanel =>
                path.EndsWith(@"Control Panel Client\nvcplui.exe", StringComparison.OrdinalIgnoreCase),
            GpuSoftwareKind.NvidiaGeForceExperience =>
                path.EndsWith(@"NVIDIA GeForce Experience\NVIDIA GeForce Experience.exe", StringComparison.OrdinalIgnoreCase),
            GpuSoftwareKind.AmdAdrenalin =>
                path.EndsWith(@"AMD\CNext\CNext\RadeonSoftware.exe", StringComparison.OrdinalIgnoreCase),
            GpuSoftwareKind.AmdCatalystControlCenter =>
                path.EndsWith(@"ATI.ACE\Core-Static\ccc.exe", StringComparison.OrdinalIgnoreCase),
            GpuSoftwareKind.IntelGraphicsSoftware =>
                path.Contains(@"Intel\Intel Graphics Software\", StringComparison.OrdinalIgnoreCase)
                && path.EndsWith(".exe", StringComparison.OrdinalIgnoreCase),
            GpuSoftwareKind.IntelArcControl =>
                path.EndsWith(@"Intel Arc Control\ArcControl.exe", StringComparison.OrdinalIgnoreCase),
            GpuSoftwareKind.IntelGraphicsCommandCenter => false,
            GpuSoftwareKind.IntelDriverSupportAssistant =>
                path.Contains(@"Intel\Driver and Support Assistant", StringComparison.OrdinalIgnoreCase)
                && path.EndsWith(".exe", StringComparison.OrdinalIgnoreCase),
            _ => false,
        };
    }

    private static bool MatchesPackage(GpuSoftwareKind kind, string raw)
    {
        if (string.IsNullOrWhiteSpace(raw))
        {
            return false;
        }

        var value = raw.Replace('/', '\\');

        return kind switch
        {
            GpuSoftwareKind.NvidiaControlPanel =>
                value.Contains("NVIDIACorp.NVIDIAControlPanel_", StringComparison.OrdinalIgnoreCase),
            GpuSoftwareKind.IntelGraphicsSoftware =>
                value.Contains("IntelGraphicsSoftware", StringComparison.OrdinalIgnoreCase)
                && (value.Contains("Packages", StringComparison.OrdinalIgnoreCase)
                    || value.Contains("AppModel", StringComparison.OrdinalIgnoreCase)
                    || value.StartsWith("Intel.", StringComparison.OrdinalIgnoreCase)
                    || value.StartsWith("IntelGraphicsSoftware", StringComparison.OrdinalIgnoreCase)),
            GpuSoftwareKind.IntelGraphicsCommandCenter =>
                value.Contains("AppUp.IntelGraphicsExperience", StringComparison.OrdinalIgnoreCase),
            _ => false,
        };
    }

    private static bool MatchesShortcut(GpuSoftwareKind kind, string shortcutName)
    {
        if (string.IsNullOrWhiteSpace(shortcutName))
        {
            return false;
        }

        return kind switch
        {
            GpuSoftwareKind.NvidiaApp => shortcutName.Contains("NVIDIA App", StringComparison.OrdinalIgnoreCase),
            GpuSoftwareKind.NvidiaControlPanel => shortcutName.Contains("NVIDIA Control Panel", StringComparison.OrdinalIgnoreCase),
            GpuSoftwareKind.NvidiaGeForceExperience => shortcutName.Contains("GeForce Experience", StringComparison.OrdinalIgnoreCase),
            // 开始菜单可能为 "AMD Software꞉ Adrenalin Edition.lnk"，使用子串匹配。
            GpuSoftwareKind.AmdAdrenalin => shortcutName.Contains("AMD Software", StringComparison.OrdinalIgnoreCase)
                                            && (shortcutName.Contains("Adrenalin", StringComparison.OrdinalIgnoreCase)
                                                || shortcutName.Contains("PRO Edition", StringComparison.OrdinalIgnoreCase)),
            GpuSoftwareKind.AmdCatalystControlCenter => shortcutName.Contains("Catalyst Control Center", StringComparison.OrdinalIgnoreCase),
            GpuSoftwareKind.IntelGraphicsSoftware => shortcutName.Contains("Intel Graphics Software", StringComparison.OrdinalIgnoreCase),
            GpuSoftwareKind.IntelArcControl => shortcutName.Contains("Arc Control", StringComparison.OrdinalIgnoreCase),
            GpuSoftwareKind.IntelGraphicsCommandCenter => shortcutName.Contains("Graphics Command Center", StringComparison.OrdinalIgnoreCase),
            _ => false,
        };
    }

    private static GpuDetectionConfidence DetermineConfidence(
        bool wmiAvailable, bool registryAvailable, GpuProbeSnapshot snapshot, HashSet<GpuProbeSource> failedSources)
    {
        if (wmiAvailable && failedSources.Count == 0)
        {
            return GpuDetectionConfidence.High;
        }

        if (wmiAvailable)
        {
            return GpuDetectionConfidence.Medium;
        }

        return registryAvailable ? GpuDetectionConfidence.Low : GpuDetectionConfidence.None;
    }

    private static string SourceDisplayName(GpuProbeSource source) => source switch
    {
        GpuProbeSource.Wmi => "WMI ",
        GpuProbeSource.Registry => "注册表 ",
        GpuProbeSource.FileSystem => "固定目录 ",
        GpuProbeSource.UninstallRegistry => "卸载信息 ",
        GpuProbeSource.AppModelRepository => "应用包注册表 ",
        GpuProbeSource.StartMenu => "开始菜单 ",
        _ => "探测来源 ",
    };

    private static string? Clean(string? value)
        => string.IsNullOrWhiteSpace(value) ? null : value.Trim();

    private static string? NormalizeWmiDate(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw))
        {
            return null;
        }

        // CIM 日期：yyyyMMddHHmmss.ffffff+zzz
        if (raw.Length >= 8
            && DateTime.TryParseExact(raw[..8], "yyyyMMdd", System.Globalization.CultureInfo.InvariantCulture,
                System.Globalization.DateTimeStyles.None, out var d))
        {
            return d.ToString("yyyy-MM-dd");
        }

        return raw;
    }

    private static string? NormalizeRegistryDate(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw))
        {
            return null;
        }

        string[] formats = ["M-d-yyyy", "MM-dd-yyyy", "yyyy-MM-dd"];
        return DateTime.TryParseExact(raw, formats, System.Globalization.CultureInfo.InvariantCulture,
            System.Globalization.DateTimeStyles.None, out var d)
            ? d.ToString("yyyy-MM-dd")
            : raw;
    }

    private sealed record Classified(
        GpuAdapterDiagnosis Adapter, bool IsBasicDisplay, bool IsBasicRender, bool IsVirtualOrSoftware);
}
