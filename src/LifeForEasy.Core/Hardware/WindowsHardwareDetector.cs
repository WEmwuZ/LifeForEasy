using System.Management;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using System.Text.RegularExpressions;
using System.Diagnostics;
using Microsoft.Win32;

namespace LifeForEasy.Core.Hardware;

/// <summary>
/// 基于 WMI 的真实硬件探测。全部为本地读取，不上传任何数据。
/// 显卡按 PNP 设备 ID 判定厂商，可靠区分集显与独显。
/// </summary>
[SupportedOSPlatform("windows")]
public sealed class WindowsHardwareDetector : IHardwareDetector
{
    /// <summary>执行一次探测。单项失败不阻断整体，返回已采集结果。</summary>
    public HardwareSnapshot Detect()
    {
        // 每个顶级步骤独立兜底：即使 System.Management 程序集缺失导致被调方法 JIT 失败，
        // 也只让对应分组降级为默认值，不影响其它分组，更不会让异常冒到 UI 层。
        var (cpuName, cores, memory) = SafeCall(
            ReadMachineInfo,
            ("未知处理器", Environment.ProcessorCount, 0L),
            "ReadMachineInfo");
        var gpus = SafeCall(ReadGpus, new List<GpuInfo>(), "ReadGpus");
        var mainboard = SafeCall<MainboardInfo?>(ReadMainboard, null, "ReadMainboard");
        var memoryInfo = SafeCall<MemoryInfo?>(() => ReadMemoryInfo(memory), null, "ReadMemoryInfo");
        var osDescription = System.Runtime.InteropServices.RuntimeInformation.OSDescription;
        var versionInfo = SafeCall<WindowsVersionInfo?>(
            () => WindowsOsInfoReader.Read(osDescription),
            null,
            "ReadWindowsVersionInfo");
        var bootMode = SafeCall(ReadBootMode, string.Empty, "ReadBootMode");
        var security = SafeCall<SecurityInfo?>(
            ReadSecurity,
            CreateSecurityPlaceholder(HardwareCollectionStatus.ComponentUnavailable),
            "ReadSecurity");
        var monitors = SafeCall(ReadMonitors, new List<MonitorInfo>(), "ReadMonitors");

        return new HardwareSnapshot(
            osDescription,
            Environment.OSVersion.Version.Build.ToString(),
            cpuName,
            cores,
            memory,
            gpus,
            DateTimeOffset.UtcNow,
            mainboard,
            memoryInfo,
            versionInfo,
            bootMode,
            security,
            monitors);
    }

    /// <summary>顶层读取包装：任何异常（含程序集/类型加载失败）都降级为给定默认值，并记录诊断日志。</summary>
    private static T SafeCall<T>(Func<T> read, T fallback, string diagnosticName)
    {
        try
        {
            return read();
        }
        catch (Exception ex)
        {
            Debug.WriteLine($"[Hardware] {diagnosticName} 失败（已降级）：{ex.GetType().FullName}: {ex.Message}");
            return fallback;
        }
    }

    private static SecurityInfo CreateSecurityPlaceholder(HardwareCollectionStatus status)
    {
        var text = HardwareCollectionStatusRules.ToFieldText(status);
        return new SecurityInfo(text, text, text, text, text, text, text)
        {
            SecureBootStatus = status,
            TpmVersionStatus = status,
            TpmStateStatus = status,
            DeviceEncryptionStatus = status,
            HyperVStatus = status,
            CpuVirtualizationStatus = status,
            VirtualizationBasedSecurityStatus = status,
        };
    }

    /// <summary>读取主板信息（厂商、型号、版本、SKU、序列号）。读取失败返回 null。</summary>
    private static MainboardInfo? ReadMainboard()
    {
        try
        {
            using var searcher = new ManagementObjectSearcher(
                "SELECT Manufacturer, Product, Version, SKU, SerialNumber FROM Win32_BaseBoard");

            foreach (var obj in searcher.Get())
            {
                using (obj)
                {
                    var info = new MainboardInfo(
                        Clean(obj["Manufacturer"]),
                        Clean(obj["Product"]),
                        Clean(obj["Version"]),
                        Clean(obj["SKU"]),
                        Clean(obj["SerialNumber"]));

                    if (info.HasData)
                    {
                        return info;
                    }
                }
            }
        }
        catch (Exception ex)
        {
            Debug.WriteLine($"[Hardware] 读取主板信息失败（已降级）：{ex.GetType().Name}");
            // WMI 不可用时返回 null，页面会显示未检测到主板信息。
        }

        // Win32_BaseBoard 不可用时退回整机产品信息，只补 SKU 与序列号。
        try
        {
            using var productSearcher = new ManagementObjectSearcher(
                "SELECT Name, Version, SKU, IdentifyingNumber FROM Win32_ComputerSystemProduct");

            foreach (var obj in productSearcher.Get())
            {
                using (obj)
                {
                    var info = new MainboardInfo(
                        string.Empty,
                        Clean(obj["Name"]),
                        Clean(obj["Version"]),
                        Clean(obj["SKU"]),
                        Clean(obj["IdentifyingNumber"]));

                    if (info.HasData)
                    {
                        return info;
                    }
                }
            }
        }
        catch (Exception ex)
        {
            Debug.WriteLine($"[Hardware] 读取整机产品信息失败（已降级）：{ex.GetType().Name}");
            // 仍不可用则保持 null。
        }

        return null;
    }

    /// <summary>
    /// 读取启动模式（UEFI / Legacy）。固件分组已移除，只保留这一个字段并放在“系统”分类下。
    /// 来源优先级：环境变量 firmware_type（Windows 启动时写入）→ 注册表 PEFirmwareType
    /// （0=BIOS，2=UEFI）→ 安全启动状态推断（Secure Boot 只存在于 UEFI 固件）。
    /// 注意：不可用“安全启动已关闭”推断为 Legacy，UEFI 也可能关闭安全启动。
    /// </summary>
    private static string ReadBootMode()
    {
        try
        {
            var firmwareType = Environment.GetEnvironmentVariable("firmware_type");
            if (!string.IsNullOrWhiteSpace(firmwareType))
            {
                return firmwareType.Trim().Equals("UEFI", StringComparison.OrdinalIgnoreCase)
                    ? "UEFI"
                    : "Legacy（BIOS）";
            }
        }
        catch (Exception ex) when (ex is System.Security.SecurityException)
        {
            // 读不到环境变量时继续走注册表。
        }

        try
        {
            using var key = Registry.LocalMachine.OpenSubKey(@"SYSTEM\CurrentControlSet\Control");
            if (key?.GetValue("PEFirmwareType") is int peType)
            {
                return peType switch
                {
                    2 => "UEFI",
                    0 => "Legacy（BIOS）",
                    _ => string.Empty,
                };
            }
        }
        catch (Exception ex) when (ex is System.Security.SecurityException
                                       or UnauthorizedAccessException
                                       or IOException)
        {
            // 继续用安全启动状态推断。
        }

        return ReadSecureBootValue() == true ? "UEFI" : string.Empty;
    }

    /// <summary>读取安全启动开关（注册表，普通权限可读）。读不到或权限不足返回 null。</summary>
    private static bool? ReadSecureBootValue()
    {
        try
        {
            using var key = Registry.LocalMachine.OpenSubKey(
                @"SYSTEM\CurrentControlSet\Control\SecureBoot\State");
            var raw = key?.GetValue("UEFISecureBootEnabled");
            return raw is int value ? value != 0 : null;
        }
        catch (Exception ex) when (ex is System.Security.SecurityException
                                       or UnauthorizedAccessException
                                       or IOException)
        {
            return null;
        }
    }

    /// <summary>
    /// 读取安全与虚拟化状态。每一项独立读取，单项失败只影响该项；不影响其它项，也不让整页失败。
    ///
    /// 状态码契约（<see cref="HardwareCollectionStatus"/>）：
    ///   - 成功取到值 → Success；
    ///   - 权限被拒绝（含 AccessDenied / PrivilegeNotHeld / UnauthorizedAccessException）→ PermissionDenied；
    ///   - 程序集/类型加载失败或 WMI 组件不可用 → ComponentUnavailable；
    ///   - WMI 命名空间不存在、查询/枚举/COM 调用失败 → QueryFailed；
    ///   - 查询成功但没有对应设备 → NotFound（展示文本“未检测到 TPM”等）；
    ///   - 其它未分类异常 → Failed；
    ///   - 尚未采集或无法判断 → Unknown。
    /// 任何底层异常消息都只写入 Debug 诊断日志，不进入字段文本。
    ///
    /// 哪些项普通权限即可读取：
    ///   - SecureBoot：HKLM SecureBoot\State，普通用户可读；
    ///   - Hyper-V：Win32_ComputerSystem.HypervisorPresent（root\cimv2），可读；
    ///   - CPU 虚拟化：Win32_Processor.VirtualizationFirmwareEnabled（root\cimv2），可读；
    ///   - VBS：root\Microsoft\Windows\DeviceGuard Win32_DeviceGuard，本机已验证普通权限可读；
    ///   - TPM：root\cimv2\Security\MicrosoftTpm，需管理员权限（本机普通权限实测 AccessDenied）；
    ///   - 设备加密/BitLocker：root\cimv2\Security\MicrosoftVolumeEncryption，需管理员权限。
    /// </summary>
    private static SecurityInfo ReadSecurity()
    {
        var secureBoot = ReadSecurityField(
            () => DescribeState(ReadSecureBootValue()),
            "SecureBoot");
        var tpmVersion = ReadSecurityField(ReadTpmVersion, "TpmVersion");
        var tpmState = ReadSecurityField(ReadTpmState, "TpmState");
        var deviceEncryption = ReadSecurityField(ReadDeviceEncryption, "DeviceEncryption");
        var hyperV = ReadSecurityField(ReadHypervisorField, "HyperV");
        var cpuVirtualization = ReadSecurityField(ReadCpuVirtualizationField, "CpuVirtualization");
        var vbs = ReadSecurityField(ReadVbsState, "Vbs");

        return new SecurityInfo(
            secureBoot.Value,
            tpmVersion.Value,
            tpmState.Value,
            deviceEncryption.Value,
            hyperV.Value,
            cpuVirtualization.Value,
            vbs.Value)
        {
            SecureBootStatus = secureBoot.Status,
            TpmVersionStatus = tpmVersion.Status,
            TpmStateStatus = tpmState.Status,
            DeviceEncryptionStatus = deviceEncryption.Status,
            HyperVStatus = hyperV.Status,
            CpuVirtualizationStatus = cpuVirtualization.Status,
            VirtualizationBasedSecurityStatus = vbs.Status,
        };
    }

    /// <summary>安全字段采集结果：展示文本 + 状态码。</summary>
    private readonly record struct SecurityFieldRead(string Value, HardwareCollectionStatus Status);

    /// <summary>
    /// 统一的安全字段读取包装：无论字段内部抛什么异常（包括程序集/类型加载失败导致的方法 JIT 异常），
    /// 或者返回值携带失败/权限不足状态（PermissionDenied / ComponentUnavailable / QueryFailed / Failed / NotFound），
    /// 都降级为状态码对应的文本，不把异常消息冒到外层。
    /// </summary>
    private static SecurityFieldRead ReadSecurityField(Func<SecurityFieldRead> read, string diagnosticName)
    {
        try
        {
            return read();
        }
        catch (Exception ex)
        {
            Debug.WriteLine($"[Hardware] 安全字段 {diagnosticName} 读取异常（已降级）：{ex.GetType().FullName}: {ex.Message}");
            var status = HardwareCollectionStatusRules.ClassifyException(ex);
            if (status is HardwareCollectionStatus.Unknown or HardwareCollectionStatus.Success)
            {
                status = HardwareCollectionStatus.Failed;
            }

            return new SecurityFieldRead(HardwareCollectionStatusRules.ToFieldText(status), status);
        }
    }

    private static SecurityFieldRead ReadSecurityField(Func<string> read, string diagnosticName)
    {
        try
        {
            var value = read();
            var status = HardwareCollectionStatusRules.InferFromValue(value);
            return new SecurityFieldRead(value, status);
        }
        catch (Exception ex)
        {
            Debug.WriteLine($"[Hardware] 安全字段 {diagnosticName} 读取异常（已降级）：{ex.GetType().FullName}: {ex.Message}");
            var status = HardwareCollectionStatusRules.ClassifyException(ex);
            if (status is HardwareCollectionStatus.Unknown or HardwareCollectionStatus.Success)
            {
                status = HardwareCollectionStatus.Failed;
            }

            return new SecurityFieldRead(HardwareCollectionStatusRules.ToFieldText(status), status);
        }
    }

    private static SecurityFieldRead ReadSecurityFieldFromOutcome(
        WmiQueryOutcome outcome,
        Func<IReadOnlyList<ManagementBaseObject>, SecurityFieldRead> parse,
        string diagnosticName)
    {
        if (!outcome.Success)
        {
            return new SecurityFieldRead(
                HardwareCollectionStatusRules.ToFieldText(outcome.Status),
                outcome.Status);
        }

        try
        {
            return parse(outcome.Objects);
        }
        catch (Exception ex)
        {
            Debug.WriteLine($"[Hardware] 安全字段 {diagnosticName} 解析异常（已降级）：{ex.GetType().FullName}: {ex.Message}");
            var status = HardwareCollectionStatusRules.ClassifyException(ex);
            if (status is HardwareCollectionStatus.Unknown or HardwareCollectionStatus.Success)
            {
                status = HardwareCollectionStatus.QueryFailed;
            }

            return new SecurityFieldRead(HardwareCollectionStatusRules.ToFieldText(status), status);
        }
        finally
        {
            foreach (var obj in outcome.Objects)
            {
                obj.Dispose();
            }
        }
    }

    private static string DescribeState(bool? value) => value switch
    {
        true => SecurityInfo.Enabled,
        false => SecurityInfo.Disabled,
        _ => SecurityInfo.Unknown,
    };

    /// <summary>WMI 查询结果：成功必有对象列表；失败携带明确状态码。</summary>
    private readonly record struct WmiQueryOutcome(IReadOnlyList<ManagementBaseObject> Objects, HardwareCollectionStatus Status)
    {
        public bool Success => Status == HardwareCollectionStatus.Success;

        public bool AccessDenied => Status == HardwareCollectionStatus.PermissionDenied;

        public static WmiQueryOutcome Denied { get; } = new([], HardwareCollectionStatus.PermissionDenied);

        public static WmiQueryOutcome FromFailure(Exception ex)
        {
            var status = HardwareCollectionStatusRules.ClassifyException(ex);
            if (status is HardwareCollectionStatus.Unknown or HardwareCollectionStatus.Success)
            {
                status = HardwareCollectionStatus.QueryFailed;
            }

            return new WmiQueryOutcome([], status);
        }
    }

    /// <summary>
    /// 以正确的作用域 + WQL 方式执行一次只读 WMI 查询，并保留错误类型。
    /// 调用方负责在遍历完成后释放每个 ManagementBaseObject。
    /// </summary>
    private static WmiQueryOutcome TryQueryWmi(string namespacePath, string wql)
    {
        ManagementScope? scope = null;
        try
        {
            scope = new ManagementScope(@"\\.\" + namespacePath);
            scope.Connect();

            using var searcher = new ManagementObjectSearcher(scope, new ObjectQuery(wql));
            var objects = new List<ManagementBaseObject>();
            foreach (ManagementBaseObject obj in searcher.Get())
            {
                objects.Add(obj);
            }

            return new WmiQueryOutcome(objects, HardwareCollectionStatus.Success);
        }
        catch (ManagementException ex) when (IsAccessDenied(ex))
        {
            return WmiQueryOutcome.Denied;
        }
        catch (UnauthorizedAccessException)
        {
            return WmiQueryOutcome.Denied;
        }
        catch (Exception ex)
        {
            // 关键修复：这里必须兜住所有异常。
            // 程序集加载失败会抛 FileNotFoundException / FileLoadException / TypeLoadException 等，
            // 它们不属于 ManagementException；此前未捕获会直接冒到 UI 层导致异常弹窗。
            // 组件/类型加载失败 → ComponentUnavailable；ManagementException / COM / 查询异常 → QueryFailed。
            Debug.WriteLine($"[Hardware] WMI 查询失败（namespace={namespacePath}，已降级）：{ex.GetType().FullName}: {ex.Message}");
            var outcome = WmiQueryOutcome.FromFailure(ex);
            return outcome;
        }
    }

    private static bool IsAccessDenied(ManagementException ex)
        => ex.ErrorCode == ManagementStatus.AccessDenied
           || ex.ErrorCode == ManagementStatus.PrivilegeNotHeld;

    private static SecurityFieldRead ReadTpmVersion()
    {
        const string ns = @"root\cimv2\Security\MicrosoftTpm";
        var outcome = TryQueryWmi(ns, "SELECT SpecVersion FROM Win32_Tpm");
        return ReadSecurityFieldFromOutcome(outcome, objects =>
        {
            foreach (var obj in objects)
            {
                var spec = Clean(obj["SpecVersion"]);
                if (spec.Length > 0)
                {
                    return new SecurityFieldRead(spec, HardwareCollectionStatus.Success);
                }
            }

            // 查询成功但没有 Win32_Tpm 实例：设备没有 TPM 或已在固件关闭，接口本身可用。
            return new SecurityFieldRead("未检测到 TPM", HardwareCollectionStatus.NotFound);
        }, "TpmVersion");
    }

    private static SecurityFieldRead ReadTpmState()
    {
        const string ns = @"root\cimv2\Security\MicrosoftTpm";
        var outcome = TryQueryWmi(
            ns,
            "SELECT IsEnabled_InitialValue, IsActivated_InitialValue, IsOwned_InitialValue FROM Win32_Tpm");
        return ReadSecurityFieldFromOutcome(outcome, objects =>
        {
            foreach (var obj in objects)
            {
                var enabled = ToBool(obj["IsEnabled_InitialValue"]);
                var activated = ToBool(obj["IsActivated_InitialValue"]);
                var owned = ToBool(obj["IsOwned_InitialValue"]);

                if (enabled is null && activated is null && owned is null)
                {
                    continue;
                }

                if (enabled == false)
                {
                    return new SecurityFieldRead(SecurityInfo.Disabled, HardwareCollectionStatus.Success);
                }

                if (enabled == true && activated == true)
                {
                    return new SecurityFieldRead(
                        owned == true ? "已启用、已激活、已拥有" : "已启用、已激活",
                        HardwareCollectionStatus.Success);
                }

                if (enabled == true)
                {
                    return new SecurityFieldRead(
                        activated == false ? "已启用、尚未激活" : SecurityInfo.Enabled,
                        HardwareCollectionStatus.Success);
                }

                return new SecurityFieldRead(SecurityInfo.Enabled, HardwareCollectionStatus.Success);
            }

            return new SecurityFieldRead("未检测到 TPM", HardwareCollectionStatus.NotFound);
        }, "TpmState");
    }

    private static SecurityFieldRead ReadDeviceEncryption()
    {
        const string ns = @"root\cimv2\Security\MicrosoftVolumeEncryption";
        var outcome = TryQueryWmi(
            ns,
            "SELECT DriveLetter, ProtectionStatus FROM Win32_EncryptableVolume");
        return ReadSecurityFieldFromOutcome(outcome, objects =>
        {
            var anyProtected = false;
            var anyRead = false;
            var anyEncrypting = false;

            foreach (var obj in objects)
            {
                var protectionStatus = ToInt32(obj["ProtectionStatus"]);
                anyRead = true;
                // ProtectionStatus：0 未加密，1 加密中，2 已加密；非 0 即处于保护/加密流程。
                if (protectionStatus == 2)
                {
                    anyProtected = true;
                }
                else if (protectionStatus != 0)
                {
                    anyEncrypting = true;
                }
            }

            if (!anyRead)
            {
                return new SecurityFieldRead(SecurityInfo.Unknown, HardwareCollectionStatus.NotFound);
            }

            if (anyProtected)
            {
                return new SecurityFieldRead(SecurityInfo.Enabled, HardwareCollectionStatus.Success);
            }

            return new SecurityFieldRead(
                anyEncrypting ? "加密中" : SecurityInfo.Disabled,
                HardwareCollectionStatus.Success);
        }, "DeviceEncryption");
    }

    private static SecurityFieldRead ReadHypervisorField()
    {
        var outcome = TryQueryWmi(@"root\cimv2", "SELECT HypervisorPresent FROM Win32_ComputerSystem");
        return ReadSecurityFieldFromOutcome(outcome, objects =>
        {
            foreach (var obj in objects)
            {
                var value = ToBool(obj["HypervisorPresent"]);
                if (value is not null)
                {
                    return new SecurityFieldRead(
                        value.Value ? SecurityInfo.Enabled : SecurityInfo.Disabled,
                        HardwareCollectionStatus.Success);
                }
            }

            return new SecurityFieldRead(SecurityInfo.Unknown, HardwareCollectionStatus.NotFound);
        }, "Hyper-V");
    }

    private static SecurityFieldRead ReadCpuVirtualizationField()
    {
        var outcome = TryQueryWmi(
            @"root\cimv2",
            "SELECT VirtualizationFirmwareEnabled FROM Win32_Processor");
        return ReadSecurityFieldFromOutcome(outcome, objects =>
        {
            foreach (var obj in objects)
            {
                var value = ToBool(obj["VirtualizationFirmwareEnabled"]);
                if (value is not null)
                {
                    return new SecurityFieldRead(
                        value.Value ? SecurityInfo.Enabled : SecurityInfo.Disabled,
                        HardwareCollectionStatus.Success);
                }
            }

            return new SecurityFieldRead(SecurityInfo.Unknown, HardwareCollectionStatus.NotFound);
        }, "CPU 虚拟化");
    }

    private static SecurityFieldRead ReadVbsState()
    {
        var outcome = TryQueryWmi(
            @"root\Microsoft\Windows\DeviceGuard",
            "SELECT VirtualizationBasedSecurityStatus FROM Win32_DeviceGuard");
        return ReadSecurityFieldFromOutcome(outcome, objects =>
        {
            foreach (var obj in objects)
            {
                var raw = obj["VirtualizationBasedSecurityStatus"];
                if (raw is null)
                {
                    continue;
                }

                return ToInt32(raw) switch
                {
                    0 => new SecurityFieldRead(SecurityInfo.Disabled, HardwareCollectionStatus.Success),
                    1 => new SecurityFieldRead("已启用但未运行", HardwareCollectionStatus.Success),
                    2 => new SecurityFieldRead(SecurityInfo.Enabled, HardwareCollectionStatus.Success),
                    _ => new SecurityFieldRead(SecurityInfo.Unknown, HardwareCollectionStatus.Success),
                };
            }

            return new SecurityFieldRead(SecurityInfo.Unknown, HardwareCollectionStatus.NotFound);
        }, "VBS");
    }

    /// <summary>
    /// 读取显示器 EDID 识别信息。WMI root\wmi 不可用时返回空列表。
    /// </summary>
    private static List<MonitorInfo> ReadMonitors()
    {
        var result = new List<MonitorInfo>();

        try
        {
            var connections = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            var connectionOutcome = TryQueryWmi(
                @"root\wmi",
                "SELECT InstanceName, VideoOutputTechnology FROM WmiMonitorConnectionParams");
            foreach (var obj in connectionOutcome.Objects)
            {
                using (obj)
                {
                    var instance = Clean(obj["InstanceName"]);
                    if (instance.Length > 0)
                    {
                        // VideoOutputTechnology 是 uint，0x80000000 表示内部面板，超出 int 范围。
                        connections[instance] = DescribeVideoOutput(ToInt64(obj["VideoOutputTechnology"]));
                    }
                }
            }

            var monitorOutcome = TryQueryWmi(
                @"root\wmi",
                "SELECT InstanceName, ManufacturerName, ProductCodeID, SerialNumberID, UserFriendlyName, YearOfManufacture, WeekOfManufacture, Active FROM WmiMonitorID");
            foreach (var obj in monitorOutcome.Objects)
            {
                using (obj)
                {
                    // 只取当前启用的显示器，拔掉或休眠的端口不展示。
                    if (ToBool(obj["Active"]) == false)
                    {
                        continue;
                    }

                    var instance = Clean(obj["InstanceName"]);
                    connections.TryGetValue(instance, out var connection);

                    result.Add(new MonitorInfo(
                        DecodeEdidString(obj["ManufacturerName"]),
                        DecodeEdidString(obj["UserFriendlyName"]) is { Length: > 0 } friendly
                            ? friendly
                            : DecodeEdidString(obj["ProductCodeID"]),
                        DecodeEdidString(obj["SerialNumberID"]),
                        FormatManufacturedDate(
                            ToInt32(obj["YearOfManufacture"]),
                            ToInt32(obj["WeekOfManufacture"])),
                        connection ?? string.Empty,
                        instance));
                }
            }
        }
        catch (Exception ex)
        {
            // EDID 命名空间不可用/程序集加载失败时返回空列表，展示层不显示显示器字段。
            Debug.WriteLine($"[Hardware] 读取显示器信息失败（已降级）：{ex.GetType().FullName}");
        }

        return result;
    }

    /// <summary>把 EDID 的 ushort 数组解码成字符串（以 0 结尾）。</summary>
    private static string DecodeEdidString(object? value)
    {
        if (value is not ushort[] codes || codes.Length == 0)
        {
            return string.Empty;
        }

        var chars = new List<char>(codes.Length);
        foreach (var code in codes)
        {
            if (code == 0)
            {
                break;
            }

            chars.Add((char)code);
        }

        return new string(chars.ToArray()).Trim();
    }

    private static string FormatManufacturedDate(int year, int week)
    {
        if (year <= 0)
        {
            return string.Empty;
        }

        if (week is <= 0 or > 53)
        {
            return year.ToString();
        }

        try
        {
            var date = new DateTime(year, 1, 1).AddDays((week - 1) * 7);
            return date.ToString("yyyy-MM-dd");
        }
        catch (Exception ex) when (ex is ArgumentOutOfRangeException)
        {
            return year.ToString();
        }
    }

    private static string DescribeVideoOutput(long technology) => technology switch
    {
        0 => "VGA",
        1 => "S-Video",
        2 => "复合视频",
        3 => "分量视频",
        4 => "DVI",
        5 => "HDMI",
        6 => "LVDS",
        9 => "SDI",
        10 => "DisplayPort（外部）",
        11 => "DisplayPort（内部）",
        12 => "UDI（外部）",
        13 => "UDI（内部）",
        14 => "SDI（外部）",
        15 => "Miracast",
        16 => "无线显示",
        2147483648L => "内部面板",
        _ => string.Empty,
    };

    private static bool? ToBool(object? value)
    {
        if (value is null)
        {
            return null;
        }

        try
        {
            return Convert.ToBoolean(value);
        }
        catch (Exception ex) when (ex is FormatException or InvalidCastException)
        {
            return null;
        }
    }

    /// <summary>
    /// 读取内存详细信息：总容量、插槽数、通道数与每条内存的品牌、类型、容量、频率。
    /// </summary>
    private static MemoryInfo? ReadMemoryInfo(long totalPhysicalBytes)
    {
        var modules = new List<MemoryModuleInfo>();
        var totalSlots = 0;

        try
        {
            using var searcher = new ManagementObjectSearcher(
                "SELECT Manufacturer, PartNumber, Capacity, Speed, ConfiguredClockSpeed, " +
                "SMBIOSMemoryType, FormFactor, BankLabel, DeviceLocator FROM Win32_PhysicalMemory");

            foreach (var obj in searcher.Get())
            {
                using (obj)
                {
                    modules.Add(new MemoryModuleInfo(
                        Clean(obj["Manufacturer"]),
                        Clean(obj["PartNumber"]),
                        ToInt64(obj["Capacity"]),
                        ToInt32(obj["Speed"]),
                        ToInt32(obj["ConfiguredClockSpeed"]),
                        FormatMemoryType(ToInt32(obj["SMBIOSMemoryType"]), ToInt32(obj["FormFactor"])),
                        Clean(obj["BankLabel"]),
                        Clean(obj["DeviceLocator"])));
                }
            }
        }
        catch (Exception ex)
        {
            // 内存详情读取失败（含程序集加载失败）时退化为只展示总容量。
            Debug.WriteLine($"[Hardware] 读取内存详情失败（已降级）：{ex.GetType().FullName}");
        }

        try
        {
            using var arraySearcher = new ManagementObjectSearcher(
                "SELECT MemoryDevices FROM Win32_PhysicalMemoryArray");

            foreach (var obj in arraySearcher.Get())
            {
                using (obj)
                {
                    totalSlots += ToInt32(obj["MemoryDevices"]);
                }
            }
        }
        catch (Exception ex)
        {
            // 插槽数读取失败时保持 0。
            Debug.WriteLine($"[Hardware] 读取内存插槽失败（已降级）：{ex.GetType().FullName}");
        }

        if (modules.Count == 0 && totalSlots == 0)
        {
            return null;
        }

        var totalBytes = modules.Sum(m => m.CapacityBytes);
        if (totalBytes <= 0)
        {
            totalBytes = totalPhysicalBytes;
        }

        var channelCount = CountMemoryChannels(modules);
        var effectiveSlots = Math.Max(totalSlots, modules.Count);
        return new MemoryInfo(
            totalBytes,
            effectiveSlots,
            modules.Count,
            channelCount,
            modules);
    }

    /// <summary>
    /// 从 BankLabel / DeviceLocator 中的 “CHANNEL A / CHANNEL B” 等标识
    /// 统计内存通道数；无法识别时返回 0。
    /// </summary>
    private static int CountMemoryChannels(IReadOnlyList<MemoryModuleInfo> modules)
    {
        var channels = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        foreach (var module in modules)
        {
            foreach (var source in new[] { module.BankLabel, module.DeviceLocator })
            {
                if (string.IsNullOrWhiteSpace(source))
                {
                    continue;
                }

                var match = Regex.Match(
                    source,
                    @"(?:CHANNEL|CH)\s*[_\-]?\s*([A-Za-z0-9]+)",
                    RegexOptions.IgnoreCase);
                if (match.Success)
                {
                    channels.Add(match.Groups[1].Value);
                    break;
                }
            }
        }

        return channels.Count;
    }

    /// <summary>SMBIOSMemoryType / FormFactor 转成可读内存类型。</summary>
    private static string FormatMemoryType(int smbiosType, int formFactor)
    {
        var type = smbiosType switch
        {
            20 => "DDR",
            21 => "DDR2",
            24 => "DDR3",
            26 => "DDR4",
            27 => "LPDDR",
            28 => "LPDDR2",
            29 => "LPDDR3",
            30 => "LPDDR4",
            32 => "HBM",
            33 => "HBM2",
            34 => "DDR5",
            35 => "LPDDR5",
            36 => "HBM3",
            _ => string.Empty,
        };

        var form = formFactor switch
        {
            8 => "DIMM",
            12 => "SODIMM",
            13 => "SRIMM",
            _ => string.Empty,
        };

        return string.Join(" ", new[] { type, form }.Where(s => s.Length > 0));
    }

    private static string Clean(object? value) => value?.ToString()?.Trim() ?? string.Empty;

    private static int ToInt32(object? value)
    {
        if (value is null)
        {
            return 0;
        }

        try
        {
            return Convert.ToInt32(value);
        }
        catch (Exception ex) when (ex is FormatException or InvalidCastException or OverflowException)
        {
            return 0;
        }
    }

    private static long ToInt64(object? value)
    {
        if (value is null)
        {
            return 0;
        }

        try
        {
            return Convert.ToInt64(value);
        }
        catch (Exception ex) when (ex is FormatException or InvalidCastException or OverflowException)
        {
            return 0;
        }
    }

    /// <summary>
    /// 读取显示适配器（非软件适配器）。
    /// 名称 / 厂商 / 驱动信息来自 Win32_VideoController；
    /// 专用显存只从 DXGI DedicatedVideoMemory 或驱动注册表 qwMemorySize 读取并交叉校验，
    /// 绝不把 32 位 AdapterRAM、共享系统内存或 PCI BAR 当作显存。
    /// </summary>
    private static List<GpuInfo> ReadGpus()
    {
        var result = new List<GpuInfo>();

        // DXGI 运行时专用显存（x64），按固定偏移读取，失败时为空列表。
        var dxgiAdapters = GpuMemoryReader.ReadDxgiAdapters();
        var usedDxgi = new HashSet<int>();

        try
        {
            using var searcher = new ManagementObjectSearcher(
                "SELECT Name, PNPDeviceID, DriverVersion, DriverDate, VideoProcessor FROM Win32_VideoController");

            foreach (var obj in searcher.Get())
            {
                using (obj)
                {
                    var name = obj["Name"]?.ToString()?.Trim();
                    if (string.IsNullOrWhiteSpace(name))
                    {
                        continue;
                    }

                    var pnp = obj["PNPDeviceID"]?.ToString();
                    var driverVersion = obj["DriverVersion"]?.ToString();
                    var driverDate = NormalizeWmiDate(obj["DriverDate"]?.ToString());

                    var vendor = GpuVendorDetector.Detect(pnp, name);

                    var (dedicatedBytes, source, matchedDxgiIndex) = ResolveDedicatedMemory(pnp, name, vendor, dxgiAdapters, usedDxgi);
                    if (matchedDxgiIndex >= 0)
                    {
                        usedDxgi.Add(matchedDxgiIndex);
                    }

                    // 集成显卡：仅按名称/厂商特征判断，不用可能被截断的显存数值推断。
                    var isIntegrated = IsIntegrated(name, vendor, dedicatedBytes);

                    result.Add(new GpuInfo(
                        name,
                        vendor,
                        pnp,
                        driverVersion,
                        driverDate,
                        isIntegrated,
                        AdapterRamBytes: null,
                        DedicatedVideoMemoryBytes: dedicatedBytes,
                        MemorySource: source));
                }
            }
        }
        catch (Exception ex)
        {
            // WMI 不可用、权限异常或程序集加载失败时降级为空集合。
            Debug.WriteLine($"[Hardware] 读取显卡信息失败（已降级）：{ex.GetType().FullName}");
        }

        return result;
    }

    /// <summary>
    /// 解析单个显卡的专用显存，返回（字节数、来源说明、匹配到的 DXGI 序号）。
    ///
    /// 交叉校验规则：
    ///   - 优先 DXGI DedicatedVideoMemory；驱动注册表 qwMemorySize 作为独立第二来源；
    ///   - 两者都在且相差 ≤ 10% → 采用 DXGI 运行时值（两者一致，可信）；
    ///   - 两者都在但相差 > 10% → 采用与硬件标称（显存容量应为 2 的幂 × 1GB/2GB…）更贴近者；
    ///   - 只有 DXGI → 用 DXGI；只有驱动注册表 → 用注册表；都没有 → null（界面显示未知）；
    ///   - 任何情况下都不使用 WMI AdapterRAM、DXGI SharedSystemMemory 或共享内存。
    /// </summary>
    private static (long? Bytes, string? Source, int DxgiIndex) ResolveDedicatedMemory(
        string? pnpDeviceId,
        string name,
        GpuVendor vendor,
        IReadOnlyList<DxgiAdapterMemory> dxgiAdapters,
        HashSet<int> usedDxgi)
    {
        var driverValue = GpuMemoryReader.ReadDriverQwMemorySize(pnpDeviceId, name);

        // 按 PCI Vendor/Device ID 匹配 DXGI 适配器：PNP 形如 PCI\VEN_1002&DEV_7550&...
        var pciVendor = ParsePnpHex(pnpDeviceId, "VEN_");
        var pciDevice = ParsePnpHex(pnpDeviceId, "DEV_");
        var matchedIndex = -1;
        long dxgiValue = 0;

        for (var i = 0; i < dxgiAdapters.Count; i++)
        {
            if (usedDxgi.Contains(i))
            {
                continue;
            }

            var adapter = dxgiAdapters[i];
            var vendorMatches = pciVendor is null || adapter.VendorId == pciVendor.Value;
            var deviceMatches = pciDevice is null || adapter.DeviceId == pciDevice.Value;
            if (vendorMatches && deviceMatches)
            {
                matchedIndex = i;
                dxgiValue = adapter.DedicatedVideoMemoryBytes;
                break;
            }
        }

        // PCI ID 匹配不到时，退而用型号名匹配（去掉厂商前缀后比较）。
        if (matchedIndex < 0)
        {
            for (var i = 0; i < dxgiAdapters.Count; i++)
            {
                if (usedDxgi.Contains(i))
                {
                    continue;
                }

                if (NameMatches(name, dxgiAdapters[i].Description))
                {
                    matchedIndex = i;
                    dxgiValue = dxgiAdapters[i].DedicatedVideoMemoryBytes;
                    break;
                }
            }
        }

        if (dxgiValue > 0 && driverValue is > 0)
        {
            var larger = Math.Max(dxgiValue, driverValue.Value);
            var difference = Math.Abs(dxgiValue - driverValue.Value);
            if (difference <= larger * 0.10)
            {
                return (dxgiValue, "DXGI IDXGIAdapter1.DedicatedVideoMemory（与驱动 qwMemorySize 交叉校验一致）", matchedIndex);
            }

            // 两来源偏差超过 10%：选数值上更贴近常见专用显存容量（1GB 的整数倍）的一边。
            var dxgiIsClean = IsCleanVramSize(dxgiValue);
            var driverIsClean = IsCleanVramSize(driverValue.Value);
            if (dxgiIsClean && !driverIsClean)
            {
                return (dxgiValue, "DXGI IDXGIAdapter1.DedicatedVideoMemory（驱动 qwMemorySize 偏差过大未采用）", matchedIndex);
            }

            if (driverIsClean && !dxgiIsClean)
            {
                return (driverValue, "驱动注册表 HardwareInformation.qwMemorySize（DXGI 值偏差过大未采用）", matchedIndex);
            }

            return (dxgiValue, "DXGI IDXGIAdapter1.DedicatedVideoMemory（两来源不一致，取运行时值）", matchedIndex);
        }

        if (dxgiValue > 0)
        {
            return (dxgiValue, "DXGI IDXGIAdapter1.DedicatedVideoMemory", matchedIndex);
        }

        if (driverValue is > 0)
        {
            return (driverValue, "驱动注册表 HardwareInformation.qwMemorySize", matchedIndex);
        }

        return (null, null, matchedIndex);
    }

    private static int? ParsePnpHex(string? pnpDeviceId, string token)
    {
        if (string.IsNullOrWhiteSpace(pnpDeviceId))
        {
            return null;
        }

        var index = pnpDeviceId.IndexOf(token, StringComparison.OrdinalIgnoreCase);
        if (index < 0)
        {
            return null;
        }

        var start = index + token.Length;
        var length = 0;
        while (start + length < pnpDeviceId.Length && length < 4
               && Uri.IsHexDigit(pnpDeviceId[start + length]))
        {
            length++;
        }

        return length == 4
               && int.TryParse(pnpDeviceId.AsSpan(start, length), System.Globalization.NumberStyles.HexNumber,
                   System.Globalization.CultureInfo.InvariantCulture, out var value)
            ? value
            : null;
    }

    private static bool NameMatches(string wmiName, string dxgiDescription)
    {
        if (string.IsNullOrWhiteSpace(wmiName) || string.IsNullOrWhiteSpace(dxgiDescription))
        {
            return false;
        }

        static string Normalize(string s) => s.Trim().ToUpperInvariant().Replace("RADEON ", string.Empty);

        var a = Normalize(wmiName);
        var b = Normalize(dxgiDescription);
        return a.Contains(b, StringComparison.Ordinal) || b.Contains(a, StringComparison.Ordinal);
    }

    /// <summary>
    /// 判断数值是否像一个正常的专用显存容量：硬件显存容量来自存储器封装，
    /// 通常是 1GB/2GB/4GB/6GB/8GB/12GB/16GB/24GB 这类整容量，
    /// 这里以“是否为 1GiB 的整数倍（或 512MiB 的整数倍）”做宽松判定。
    /// </summary>
    private static bool IsCleanVramSize(long bytes)
    {
        const long halfGib = 512L * 1024 * 1024;
        return bytes > 0 && bytes % halfGib == 0;
    }

    /// <summary>
    /// 判断是否集成显卡。内置显卡普遍共享内存、专用显存偏小；
    /// Intel 的核显名称特征明显，直接按名称判定。
    /// </summary>
    private static bool IsIntegrated(string name, GpuVendor vendor, long? dedicatedRamBytes)
    {
        var upper = name.ToUpperInvariant();
        if (upper.Contains("UHD GRAPHICS", StringComparison.Ordinal)
            || upper.Contains("HD GRAPHICS", StringComparison.Ordinal)
            || upper.Contains("IRIS", StringComparison.Ordinal)
            || upper.Contains("RADEON(TM) GRAPHICS", StringComparison.Ordinal)
            || upper.Contains("RADEON GRAPHICS", StringComparison.Ordinal)
            || upper.Contains("INTEL(R) ARC(TM) GRAPHICS", StringComparison.Ordinal))
        {
            return true;
        }

        // 专用显存低于 512MB 视为集成或低端共享方案（仅当读取到真实专用显存时才这样判断）。
        return dedicatedRamBytes is > 0 and < 512L * 1024 * 1024;
    }

    /// <summary>把 WMI 的 CIM 日期（yyyyMMddHHmmss.ffffff+zzz）转成可读日期。</summary>
    private static string? NormalizeWmiDate(string? cimDate)
    {
        if (string.IsNullOrWhiteSpace(cimDate) || cimDate.Length < 8)
        {
            return cimDate;
        }

        return DateTime.TryParseExact(
            cimDate[..8],
            "yyyyMMdd",
            System.Globalization.CultureInfo.InvariantCulture,
            System.Globalization.DateTimeStyles.None,
            out var date)
            ? date.ToString("yyyy-MM-dd")
            : cimDate;
    }

    /// <summary>读取 CPU 与物理内存。</summary>
    private static (string CpuName, int Cores, long Memory) ReadMachineInfo()
    {
        string cpu = "未知处理器";
        int cores = Environment.ProcessorCount;
        long memory = 0;

        try
        {
            using var cpuSearcher = new ManagementObjectSearcher(
                "SELECT Name, NumberOfLogicalProcessors FROM Win32_Processor");
            foreach (var obj in cpuSearcher.Get())
            {
                using (obj)
                {
                    cpu = obj["Name"]?.ToString()?.Trim() ?? cpu;
                    var logical = obj["NumberOfLogicalProcessors"];
                    if (logical is not null)
                    {
                        cores = Convert.ToInt32(logical);
                    }

                    break;
                }
            }
        }
        catch (Exception ex)
        {
            // 保留默认值。
            Debug.WriteLine($"[Hardware] 读取处理器信息失败（已降级）：{ex.GetType().FullName}");
        }

        try
        {
            using var memSearcher = new ManagementObjectSearcher(
                "SELECT TotalPhysicalMemory FROM Win32_ComputerSystem");
            foreach (var obj in memSearcher.Get())
            {
                using (obj)
                {
                    var total = obj["TotalPhysicalMemory"];
                    if (total is not null)
                    {
                        memory = Convert.ToInt64(total);
                    }

                    break;
                }
            }
        }
        catch (Exception ex)
        {
            // 保留默认值。
            Debug.WriteLine($"[Hardware] 读取物理内存信息失败（已降级）：{ex.GetType().FullName}");
        }

        return (cpu, cores, memory);
    }
}
