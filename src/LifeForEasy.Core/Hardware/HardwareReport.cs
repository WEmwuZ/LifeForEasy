using System.Text.Json.Serialization;

namespace LifeForEasy.Core.Hardware;

/// <summary>
/// 硬件信息的一个字段。
/// </summary>
/// <param name="Name">字段显示名。</param>
/// <param name="Value">
/// 字段值。缺失时统一为空串，由展示层显示“未知”；
/// 布尔类状态用“已启用 / 已关闭 / 未知”三种文本，不使用 null。
/// </param>
/// <param name="Source">取值来源，供排查与文档对照。</param>
/// <param name="Status">字段采集状态码，区分成功、权限不足、组件缺失、查询失败、未检测到设备等。</param>
public sealed record HardwareField(
    string Name,
    string Value,
    string Source,
    HardwareCollectionStatus Status = HardwareCollectionStatus.Unknown)
{
    /// <summary>字段的有效状态：未显式提供状态码时按展示文本推断（兼容旧快照与旧传输载荷）。</summary>
    [JsonIgnore]
    public HardwareCollectionStatus EffectiveStatus
        => Status == HardwareCollectionStatus.Unknown
            ? HardwareCollectionStatusRules.InferFromValue(Value)
            : Status;

    /// <summary>字段值是否缺失。</summary>
    [JsonIgnore]
    public bool IsMissing => string.IsNullOrWhiteSpace(Value);

    /// <summary>展示文本：缺失时统一显示“未知”。</summary>
    [JsonIgnore]
    public string DisplayValue => IsMissing ? HardwareReport.UnknownText : Value;

    /// <summary>该字段是否因权限不足未能读取。</summary>
    [JsonIgnore]
    public bool IsPermissionDenied => EffectiveStatus == HardwareCollectionStatus.PermissionDenied;

    /// <summary>该字段是否因采集组件缺失、查询失败或其它错误而不可用。</summary>
    [JsonIgnore]
    public bool IsCollectionFailure => HardwareCollectionStatusRules.IsFailure(EffectiveStatus);
}

/// <summary>
/// 硬件信息的一个分组。分组键固定为
/// <c>system / processor / board / memory / display / security</c>。
/// 固件分组已移除：BIOS 厂商、版本、日期不再展示，启动模式移到 system 分组。
/// </summary>
/// <param name="Key">分组键。</param>
/// <param name="Title">分组标题。</param>
/// <param name="Fields">该分组的字段，按展示顺序排列。</param>
public sealed record HardwareGroup(string Key, string Title, IReadOnlyList<HardwareField> Fields)
{
    /// <summary>是否采集到任何有效字段。</summary>
    [JsonIgnore]
    public bool HasData => Fields.Any(f => !f.IsMissing);

    /// <summary>该分组是否存在因权限不足而未能读取的字段。</summary>
    [JsonIgnore]
    public bool HasPermissionDenied => Fields.Any(f => f.IsPermissionDenied);

    /// <summary>该分组中因权限不足未能读取的字段名。</summary>
    [JsonIgnore]
    public IReadOnlyList<string> PermissionDeniedFields
        => Fields.Where(f => f.IsPermissionDenied).Select(f => f.Name).ToList();

    /// <summary>该分组是否存在采集异常字段。</summary>
    [JsonIgnore]
    public bool HasCollectionFailure => Fields.Any(f => f.IsCollectionFailure);
}

/// <summary>
/// 硬件信息接口的统一返回结果。所有分组在同一层级，
/// 显卡不再单独分列，而是并入 <c>display</c> 分组。
///
/// 空值约定：
///   - 字符串字段缺失时为空串（不是 null），展示层显示“未知”；
///   - 状态类字段只有“已启用 / 已关闭 / 未知”三种取值；
///   - 某一分组整体读取失败时，该分组仍存在，只是字段全部为空串，
///     不影响其它分组，也不让整页失败。
/// </summary>
public sealed record HardwareReport(IReadOnlyList<HardwareGroup> Groups)
{
    /// <summary>缺失值的统一展示文本。</summary>
    public const string UnknownText = "未知";

    /// <summary>分组键常量，避免各处硬编码字符串。</summary>
    public const string SystemKey = "system";

    /// <summary>处理器分组键。</summary>
    public const string ProcessorKey = "processor";

    /// <summary>主板分组键。</summary>
    public const string BoardKey = "board";

    /// <summary>内存分组键。</summary>
    public const string MemoryKey = "memory";

    /// <summary>显示分组键（显卡与显示器合并）。</summary>
    public const string DisplayKey = "display";

    /// <summary>安全与虚拟化分组键。</summary>
    public const string SecurityKey = "security";

    /// <summary>字段值“权限不足”：接口存在但当前权限被拒绝。</summary>
    public const string PermissionDeniedText = SecurityInfo.PermissionDenied;

    /// <summary>空报告：未获许可或探测不可用时返回，分组齐全但字段全空。</summary>
    public static HardwareReport Empty { get; } = FromSnapshot(HardwareSnapshot.Empty);

    /// <summary>按分组键查找，找不到返回 null。</summary>
    public HardwareGroup? Find(string key)
        => Groups.FirstOrDefault(g => string.Equals(g.Key, key, StringComparison.Ordinal));

    /// <summary>是否存在因权限不足而未能读取的字段（决定是否显示“申请权限”按钮）。</summary>
    [JsonIgnore]
    public bool HasPermissionDenied
        => Groups.Any(g => g.HasPermissionDenied);

    /// <summary>因权限不足未能读取的字段名（用于界面提示）。</summary>
    [JsonIgnore]
    public IReadOnlyList<string> PermissionDeniedFields
        => Groups.SelectMany(g => g.PermissionDeniedFields).ToList();

    /// <summary>整份报告最严重的采集失败状态（不含权限不足）；全部正常时返回 Unknown。</summary>
    [JsonIgnore]
    public HardwareCollectionStatus FailureStatus
        => HardwareCollectionStatusRules.FindFailureStatus(this);

    /// <summary>是否存在采集组件缺失、WMI 查询失败或其它采集失败字段。</summary>
    [JsonIgnore]
    public bool HasCollectionFailure => FailureStatus != HardwareCollectionStatus.Unknown;

    /// <summary>采集异常字段的名称列表（不含权限不足与正常字段）。</summary>
    [JsonIgnore]
    public IReadOnlyList<string> CollectionFailureFields
        => Groups.SelectMany(g => g.Fields)
            .Where(f => f.IsCollectionFailure)
            .Select(f => f.Name)
            .ToList();

    /// <summary>整份报告的汇总状态：失败 &gt; 权限不足 &gt; 有成功数据 &gt; 未知。</summary>
    [JsonIgnore]
    public HardwareCollectionStatus CollectionStatus
        => HardwareCollectionStatusRules.Summarize(this);

    /// <summary>
    /// 构造一份“采集整体失败”的报告：保留六个分组与字段名，字段值与状态码
    /// 统一标记为给定失败状态，不包含任何底层异常文本。
    /// </summary>
    public static HardwareReport CreateFailure(HardwareCollectionStatus status)
    {
        if (status is HardwareCollectionStatus.Unknown or HardwareCollectionStatus.Success)
        {
            status = HardwareCollectionStatus.Failed;
        }

        var text = HardwareCollectionStatusRules.ToFieldText(status);
        var groups = Empty.Groups
            .Select(group => group with
            {
                Fields = group.Fields
                    .Select(field => new HardwareField(field.Name, text, field.Source, status))
                    .ToList(),
            })
            .ToList();
        return new HardwareReport(groups);
    }

    /// <summary>
    /// 把一次新的本地采集结果（fresh）与管理员权限下采集到的结果（elevated）合并：
    /// 同一分组同一字段，elevated 有值时以 elevated 为准（管理接口读到的才是真实状态），
    /// elevated 缺失时保留 fresh 的本地值；fresh 没有的分组/字段原样附加。
    /// 纯函数，不触碰系统接口。
    /// </summary>
    public static HardwareReport Merge(HardwareReport fresh, HardwareReport? elevated)
    {
        ArgumentNullException.ThrowIfNull(fresh);
        if (elevated is null || elevated.Groups.Count == 0)
        {
            return fresh;
        }

        var mergedGroups = new List<HardwareGroup>();
        foreach (var group in fresh.Groups)
        {
            var elevatedGroup = elevated.Find(group.Key);
            if (elevatedGroup is null)
            {
                mergedGroups.Add(group);
                continue;
            }

            var fields = new List<HardwareField>();
            foreach (var field in group.Fields)
            {
                var elevatedField = elevatedGroup.Fields.FirstOrDefault(f =>
                    string.Equals(f.Name, field.Name, StringComparison.Ordinal));
                fields.Add(PreferElevatedField(field, elevatedField) ? elevatedField! : field);
            }

            // elevated 里有而 fresh 没有的字段（例如某些系统上多出来的项）也补进来。
            foreach (var elevatedField in elevatedGroup.Fields)
            {
                if (!fields.Any(f => string.Equals(f.Name, elevatedField.Name, StringComparison.Ordinal)))
                {
                    fields.Add(elevatedField);
                }
            }

            mergedGroups.Add(group with { Fields = fields });
        }

        foreach (var elevatedGroup in elevated.Groups)
        {
            if (!mergedGroups.Any(g => string.Equals(g.Key, elevatedGroup.Key, StringComparison.Ordinal)))
            {
                mergedGroups.Add(elevatedGroup);
            }
        }

        return new HardwareReport(mergedGroups);
    }

    /// <summary>
    /// 同名字段合并取舍：管理员采集拿到有效值（成功或未检测到设备）时以管理员结果为准；
    /// 管理员采集缺失或失败（组件不可用/查询失败/仍权限不足）时，保留本地 fresh 中可用的真实值，
    /// 避免管理员侧一次失败就把本地已知状态覆盖成失败占位。
    /// </summary>
    private static bool PreferElevatedField(HardwareField fresh, HardwareField? elevated)
    {
        if (elevated is null || elevated.IsMissing)
        {
            return false;
        }

        var elevatedStatus = elevated.EffectiveStatus;
        if (elevatedStatus is HardwareCollectionStatus.Success or HardwareCollectionStatus.NotFound)
        {
            return true;
        }

        var freshStatus = fresh.EffectiveStatus;
        if (!fresh.IsMissing && freshStatus is HardwareCollectionStatus.Success or HardwareCollectionStatus.NotFound)
        {
            return false;
        }

        return true;
    }

    /// <summary>
    /// 由一次探测快照构建统一分组报告。纯函数，不触碰 WMI / 注册表，
    /// 因此快照里缺失的部分只会变成空字段，不会抛异常。
    /// </summary>
    public static HardwareReport FromSnapshot(HardwareSnapshot snapshot)
    {
        ArgumentNullException.ThrowIfNull(snapshot);

        return new HardwareReport(
        [
            BuildSystem(snapshot),
            BuildProcessor(snapshot),
            BuildBoard(snapshot),
            BuildMemory(snapshot),
            BuildDisplay(snapshot),
            BuildSecurity(snapshot),
        ]);
    }

    private static HardwareGroup BuildProcessor(HardwareSnapshot snapshot)
    {
        const string source = "WMI Win32_Processor";

        return new HardwareGroup(ProcessorKey, "处理器",
        [
            Field("型号", snapshot.CpuName, source + ".Name"),
            Field(
                "逻辑处理器数",
                snapshot.LogicalProcessorCount > 0
                    ? snapshot.LogicalProcessorCount.ToString()
                    : string.Empty,
                source + ".NumberOfLogicalProcessors"),
        ]);
    }

    private static HardwareGroup BuildSystem(HardwareSnapshot snapshot)
    {
        const string source = @"HKLM\SOFTWARE\Microsoft\Windows NT\CurrentVersion";
        var version = snapshot.WindowsVersion;
        var build = version is null || string.IsNullOrWhiteSpace(version.Build)
            ? snapshot.OsBuild
            : version.Build;

        return new HardwareGroup(SystemKey, "系统",
        [
            Field("显示版本", version?.DisplayVersion, source + @"\DisplayVersion"),
            Field("版本号", build, source + @"\CurrentBuild + UBR"),
            Field("主版本号", version?.CurrentBuild, source + @"\CurrentBuild"),
            Field("修订号（UBR）", version?.Ubr, source + @"\UBR"),
            Field("构建分支", version?.BuildBranch, source + @"\BuildBranch"),
            Field("构建标识", version?.BuildLabEx, source + @"\BuildLabEx"),
            Field("产品名称", version?.ProductName, source + @"\ProductName"),
            Field("版本 ID", version?.EditionId, source + @"\EditionID"),
            Field("安装类型", version?.InstallationType, source + @"\InstallationType"),
            Field("安装日期", version?.InstallDate, source + @"\InstallDate"),
            Field("系统架构", version?.Architecture, "RuntimeInformation.OSArchitecture"),
            Field("发布渠道", version?.ChannelLabel, @"HKLM\SOFTWARE\Microsoft\WindowsSelfHost"),
            Field(
                "启动模式",
                snapshot.BootMode,
                @"环境变量 firmware_type / HKLM\SYSTEM\CurrentControlSet\Control\PEFirmwareType / SecureBoot\State"),
        ]);
    }

    private static HardwareGroup BuildBoard(HardwareSnapshot snapshot)
    {
        const string source = "WMI Win32_BaseBoard / Win32_ComputerSystemProduct";
        var board = snapshot.Mainboard;

        return new HardwareGroup(BoardKey, "主板",
        [
            Field("厂商", board?.Manufacturer, source + ".Manufacturer"),
            Field("型号", board?.Product, source + ".Product"),
            Field("版本", board?.Version, source + ".Version"),
            Field("SKU", board?.Sku, source + ".SKU"),
            Field("序列号", board?.SerialNumber, source + ".SerialNumber"),
        ]);
    }

    private static HardwareGroup BuildMemory(HardwareSnapshot snapshot)
    {
        const string source = "WMI Win32_PhysicalMemory / Win32_PhysicalMemoryArray";
        var memory = snapshot.Memory;
        var fields = new List<HardwareField>
        {
            Field(
                "总容量",
                memory is null
                    ? (snapshot.TotalPhysicalMemoryBytes > 0
                        ? FormatBytes(snapshot.TotalPhysicalMemoryBytes)
                        : string.Empty)
                    : FormatBytes(memory.TotalBytes),
                source + ".Capacity / Win32_ComputerSystem.TotalPhysicalMemory"),
            Field("插槽总数", memory is null ? string.Empty : FormatCount(memory.TotalSlots), source + ".MemoryDevices"),
            Field("已用插槽", memory is null ? string.Empty : FormatCount(memory.PopulatedSlots), source + ".模块数"),
            Field("通道数", memory is null ? string.Empty : FormatCount(memory.ChannelCount), source + ".BankLabel"),
        };

        var moduleIndex = 0;
        foreach (var module in memory?.Modules ?? [])
        {
            moduleIndex++;
            fields.Add(Field(
                $"内存 {moduleIndex}",
                FormatMemoryModule(module),
                source + ".Manufacturer/Capacity/Speed/SMBIOSMemoryType"));
        }

        return new HardwareGroup(MemoryKey, "内存", fields);
    }

    private static HardwareGroup BuildDisplay(HardwareSnapshot snapshot)
    {
        var fields = new List<HardwareField>();

        // 显卡与显示器同属 display 分组，不再单独分列。
        for (var index = 0; index < snapshot.Gpus.Count; index++)
        {
            var gpu = snapshot.Gpus[index];
            var prefix = snapshot.Gpus.Count > 1 ? $"显卡 {index + 1} · " : "显卡 · ";
            fields.Add(Field($"{prefix}名称", gpu.Name, "WMI Win32_VideoController.Name"));
            fields.Add(Field($"{prefix}厂商", VendorName(gpu.Vendor), "WMI Win32_VideoController.PNPDeviceID"));
            fields.Add(Field($"{prefix}类型", gpu.IsIntegrated ? "集成显卡" : "独立显卡", "WMI Win32_VideoController.Name / PNPDeviceID"));
            fields.Add(Field($"{prefix}驱动版本", gpu.DriverVersion, "WMI Win32_VideoController.DriverVersion"));
            fields.Add(Field($"{prefix}驱动日期", gpu.DriverDate, "WMI Win32_VideoController.DriverDate"));
            fields.Add(Field(
                $"{prefix}专用显存",
                gpu.DedicatedVideoMemoryBytes is > 0 ? FormatBytes(gpu.DedicatedVideoMemoryBytes.Value) : string.Empty,
                gpu.MemorySource ?? "DXGI IDXGIAdapter1.DedicatedVideoMemory / 驱动注册表 HardwareInformation.qwMemorySize"));
        }

        var monitors = snapshot.Monitors ?? [];
        for (var index = 0; index < monitors.Count; index++)
        {
            var monitor = monitors[index];
            var prefix = monitors.Count > 1 ? $"显示器 {index + 1} · " : "显示器 · ";
            fields.Add(Field($"{prefix}厂商", monitor.Manufacturer, "WMI root\\wmi WmiMonitorID.ManufacturerName"));
            fields.Add(Field($"{prefix}型号", monitor.Model, "WMI root\\wmi WmiMonitorID.UserFriendlyName / ProductCodeID"));
            fields.Add(Field($"{prefix}序列号", monitor.SerialNumber, "WMI root\\wmi WmiMonitorID.SerialNumberID"));
            fields.Add(Field($"{prefix}生产日期", monitor.ManufacturedDate, "WMI root\\wmi WmiMonitorID.YearOfManufacture / WeekOfManufacture"));
            fields.Add(Field($"{prefix}连接方式", monitor.ConnectionType, "WMI root\\wmi WmiMonitorConnectionParams.VideoOutputTechnology"));
            fields.Add(Field($"{prefix}EDID 标识", monitor.EdidId, "WMI root\\wmi WmiMonitorID.InstanceName"));
        }

        return new HardwareGroup(DisplayKey, "显示", fields);
    }

    private static HardwareGroup BuildSecurity(HardwareSnapshot snapshot)
    {
        var security = snapshot.Security;

        return new HardwareGroup(SecurityKey, "安全与虚拟化",
        [
            // 参数顺序：快照字段名是 SecureBoot，映射到组内显示名“安全启动”。
            FieldWithStatus("安全启动", security?.SecureBoot, security?.SecureBootStatus ?? HardwareCollectionStatus.Unknown, @"HKLM\SYSTEM\CurrentControlSet\Control\SecureBoot\State\UEFISecureBootEnabled"),
            FieldWithStatus("TPM 版本", security?.TpmVersion, security?.TpmVersionStatus ?? HardwareCollectionStatus.Unknown, @"WMI root\cimv2\Security\MicrosoftTpm Win32_Tpm.SpecVersion"),
            FieldWithStatus("TPM 状态", security?.TpmState, security?.TpmStateStatus ?? HardwareCollectionStatus.Unknown, @"WMI root\cimv2\Security\MicrosoftTpm Win32_Tpm.IsEnabled/IsActivated/IsOwned"),
            FieldWithStatus("设备加密 / BitLocker", security?.DeviceEncryption, security?.DeviceEncryptionStatus ?? HardwareCollectionStatus.Unknown, @"WMI root\cimv2\Security\MicrosoftVolumeEncryption Win32_EncryptableVolume.ProtectionStatus"),
            FieldWithStatus("Hyper-V", security?.HyperV, security?.HyperVStatus ?? HardwareCollectionStatus.Unknown, "WMI Win32_ComputerSystem.HypervisorPresent"),
            FieldWithStatus("CPU 虚拟化（VT-x / SVM）", security?.CpuVirtualization, security?.CpuVirtualizationStatus ?? HardwareCollectionStatus.Unknown, "WMI Win32_Processor.VirtualizationFirmwareEnabled"),
            FieldWithStatus("基于虚拟化的安全性（VBS）", security?.VirtualizationBasedSecurity, security?.VirtualizationBasedSecurityStatus ?? HardwareCollectionStatus.Unknown, @"WMI root\Microsoft\Windows\DeviceGuard Win32_DeviceGuard.VirtualizationBasedSecurityStatus"),
        ]);
    }

    /// <summary>
    /// 安全状态字段：保留状态码；空串按“未知”展示；
    /// “权限不足”原样保留（由界面以醒目状态展示并提供申请权限入口）；
    /// “组件不可用 / 查询失败 / 采集失败”等异常文本不包含底层异常消息。
    /// </summary>
    private static HardwareField FieldWithStatus(
        string name,
        string? value,
        HardwareCollectionStatus status,
        string source)
    {
        var trimmed = value?.Trim() ?? string.Empty;
        var effective = status == HardwareCollectionStatus.Unknown
            ? HardwareCollectionStatusRules.InferFromValue(trimmed)
            : status;
        if (trimmed.Length == 0 && effective is not (HardwareCollectionStatus.Unknown or HardwareCollectionStatus.Success))
        {
            trimmed = HardwareCollectionStatusRules.ToFieldText(effective);
        }

        return new HardwareField(name, trimmed, source, effective);
    }

    private static HardwareField Field(string name, string? value, string source)
        => new(name, value?.Trim() ?? string.Empty, source);

    private static string FormatCount(int value) => value > 0 ? value.ToString() : string.Empty;

    private static string FormatMemoryModule(MemoryModuleInfo module)
    {
        var parts = new List<string>();
        if (!string.IsNullOrWhiteSpace(module.Manufacturer))
        {
            parts.Add(module.Manufacturer);
        }

        if (!string.IsNullOrWhiteSpace(module.PartNumber))
        {
            parts.Add(module.PartNumber);
        }

        if (!string.IsNullOrWhiteSpace(module.MemoryType))
        {
            parts.Add(module.MemoryType);
        }

        if (module.CapacityBytes > 0)
        {
            parts.Add(FormatBytes(module.CapacityBytes));
        }

        if (module.SpeedMHz > 0)
        {
            parts.Add($"{module.SpeedMHz} MHz");
        }

        if (!string.IsNullOrWhiteSpace(module.BankLabel))
        {
            parts.Add(module.BankLabel);
        }

        return string.Join(" · ", parts);
    }

    private static string FormatBytes(long bytes)
    {
        if (bytes <= 0)
        {
            return string.Empty;
        }

        string[] units = ["B", "KB", "MB", "GB", "TB"];
        double value = bytes;
        var unit = 0;
        while (value >= 1024 && unit < units.Length - 1)
        {
            value /= 1024;
            unit++;
        }

        return $"{value:0.#} {units[unit]}";
    }

    private static string VendorName(GpuVendor vendor) => vendor switch
    {
        GpuVendor.Nvidia => "NVIDIA",
        GpuVendor.Amd => "AMD",
        GpuVendor.Intel => "Intel",
        GpuVendor.Microsoft => "Microsoft 基础适配器",
        _ => UnknownText,
    };
}
