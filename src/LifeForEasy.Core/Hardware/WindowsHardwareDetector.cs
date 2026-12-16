using System.Management;
using System.Runtime.Versioning;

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
        var (cpuName, cores, memory) = ReadMachineInfo();
        var gpus = ReadGpus();

        return new HardwareSnapshot(
            System.Runtime.InteropServices.RuntimeInformation.OSDescription,
            Environment.OSVersion.Version.Build.ToString(),
            cpuName,
            cores,
            memory,
            gpus,
            DateTimeOffset.UtcNow);
    }

    /// <summary>
    /// 从 Win32_VideoController 读取显示适配器。
    /// 按 PNP 设备 ID 判厂商；按显存大小与名称判断集成显卡。
    /// </summary>
    private static List<GpuInfo> ReadGpus()
    {
        var result = new List<GpuInfo>();

        try
        {
            using var searcher = new ManagementObjectSearcher(
                "SELECT Name, PNPDeviceID, DriverVersion, DriverDate, AdapterRAM, VideoProcessor FROM Win32_VideoController");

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

                    // AdapterRAM 是 32 位字段，超过 4GB 会溢出，此时按未知处理。
                    long? ram = null;
                    var rawRam = obj["AdapterRAM"];
                    if (rawRam is not null)
                    {
                        var parsed = Convert.ToInt64(rawRam);
                        if (parsed > 0 && parsed < uint.MaxValue)
                        {
                            ram = parsed;
                        }
                    }

                    var vendor = GpuVendorDetector.Detect(pnp, name);
                    var isIntegrated = IsIntegrated(name, vendor, ram);

                    result.Add(new GpuInfo(
                        name, vendor, pnp, driverVersion, driverDate, isIntegrated, ram));
                }
            }
        }
        catch (ManagementException)
        {
            // WMI 不可用时返回空集合，UI 会提示未检测到显卡。
        }
        catch (UnauthorizedAccessException)
        {
            // 权限异常同样降级处理。
        }

        return result;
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
            || upper.Contains("IRIS", StringComparison.Ordinal))
        {
            return true;
        }

        // 专用显存低于 512MB 视为集成或低端共享方案。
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
        catch (Exception ex) when (ex is ManagementException or UnauthorizedAccessException)
        {
            // 保留默认值。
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
        catch (Exception ex) when (ex is ManagementException or UnauthorizedAccessException)
        {
            // 保留默认值。
        }

        return (cpu, cores, memory);
    }
}