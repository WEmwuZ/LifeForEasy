namespace LifeForEasy.Core.Hardware;

/// <summary>
/// 硬件信息报告 → 快照的纯逻辑还原：从管理员采集的统一分组报告（display 分组）
/// 还原显卡列表 <see cref="GpuInfo"/>，用于在管理员读取成功后填充共享硬件缓存，
/// 让显卡引导等模块直接复用，无需再次启动普通 WMI/DXGI 探测。
///
/// 仅解析报告字段文本（由 <see cref="HardwareReport.FromSnapshot"/> 生成），
/// 不访问注册表、WMI、DXGI 或任何系统状态，便于确定性单元测试。
/// 管理员报告不包含 PNP 设备 ID，因此还原出的 <see cref="GpuInfo.PnpDeviceId"/> 为 null，
/// 厂商优先按报告里的“厂商”字段识别，缺失时按显卡名称兜底。
/// </summary>
public static class HardwareReportSnapshot
{
    /// <summary>
    /// 从分组报告还原一个只含显卡信息的快照。报告中未识别到任何可用显卡时返回 null，
    /// 调用方据此不覆盖共享缓存中已有的有效数据。
    /// </summary>
    public static HardwareSnapshot? FromReport(HardwareReport? report, DateTimeOffset capturedAt)
    {
        var gpus = ParseGpus(report?.Find(HardwareReport.DisplayKey));
        if (gpus.Count == 0)
        {
            return null;
        }

        return new HardwareSnapshot(
            OsDescription: string.Empty,
            OsBuild: string.Empty,
            CpuName: string.Empty,
            LogicalProcessorCount: 0,
            TotalPhysicalMemoryBytes: 0,
            Gpus: gpus,
            CapturedAt: capturedAt == default ? DateTimeOffset.Now : capturedAt);
    }

    /// <summary>解析 display 分组里的显卡字段为 <see cref="GpuInfo"/> 列表。</summary>
    public static IReadOnlyList<GpuInfo> ParseGpus(HardwareGroup? display)
    {
        var result = new List<GpuInfo>();
        if (display is null)
        {
            return result;
        }

        // 字段名形如“显卡 · 名称”或“显卡 1 · 名称 / 显卡 2 · 名称”（多显卡时带序号）。
        var groups = new SortedDictionary<int, Dictionary<string, HardwareField>>();
        foreach (var field in display.Fields)
        {
            if (!TryParseIndexOf(field.Name, "显卡", out var index, out var property))
            {
                continue;
            }

            if (!groups.TryGetValue(index, out var map))
            {
                map = new Dictionary<string, HardwareField>(StringComparer.Ordinal);
                groups[index] = map;
            }

            map[property] = field;
        }

        foreach (var map in groups.Values)
        {
            var nameField = map.GetValueOrDefault("名称");
            if (nameField is null || !IsUsable(nameField))
            {
                continue;
            }

            var name = nameField.Value;
            var vendorField = map.GetValueOrDefault("厂商");
            var vendor = ParseVendor(
                vendorField is not null && IsUsable(vendorField) ? vendorField.Value : null,
                name);

            var typeField = map.GetValueOrDefault("类型");
            var isIntegrated = typeField is not null
                               && IsUsable(typeField)
                               && string.Equals(typeField.Value, "集成显卡", StringComparison.Ordinal);

            var driverField = map.GetValueOrDefault("驱动版本");
            var driverDateField = map.GetValueOrDefault("驱动日期");
            var vramField = map.GetValueOrDefault("专用显存");

            var vramBytes = vramField is not null && IsUsable(vramField)
                ? ParseCapacity(vramField.Value)
                : 0;

            result.Add(new GpuInfo(
                name,
                vendor,
                PnpDeviceId: null,
                DriverVersion: driverField is not null && IsUsable(driverField) ? driverField.Value : null,
                DriverDate: driverDateField is not null && IsUsable(driverDateField) ? driverDateField.Value : null,
                IsIntegrated: isIntegrated,
                AdapterRamBytes: null,
                DedicatedVideoMemoryBytes: vramBytes > 0 ? vramBytes : null,
                MemorySource: vramField is not null && vramBytes > 0 ? NullIfWhiteSpace(vramField.Source) : null));
        }

        return result;
    }

    /// <summary>
    /// 解析“显卡 · 名称 / 显卡 1 · 名称”或“显示器 · 型号 / 显示器 1 · 型号”形式的字段名，
    /// 输出从 0 开始的序号与属性名。其它字段名返回 false。
    /// </summary>
    private static bool TryParseIndexOf(string fieldName, string prefixText, out int index, out string property)
    {
        index = -1;
        property = string.Empty;

        if (string.IsNullOrEmpty(fieldName) || !fieldName.StartsWith(prefixText, StringComparison.Ordinal))
        {
            return false;
        }

        var separator = fieldName.IndexOf(" · ", StringComparison.Ordinal);
        if (separator <= 0)
        {
            return false;
        }

        property = fieldName[(separator + 3)..].Trim();
        if (property.Length == 0)
        {
            return false;
        }

        var prefix = fieldName[prefixText.Length..separator].Trim();
        if (prefix.Length == 0)
        {
            index = 0;
            return true;
        }

        if (int.TryParse(prefix, out var parsed) && parsed > 0)
        {
            index = parsed - 1;
            return true;
        }

        return false;
    }

    private static GpuVendor ParseVendor(string? vendorText, string gpuName)
    {
        switch (vendorText?.Trim())
        {
            case "NVIDIA":
                return GpuVendor.Nvidia;
            case "AMD":
                return GpuVendor.Amd;
            case "Intel":
                return GpuVendor.Intel;
            case "Microsoft 基础适配器":
            case "Microsoft":
                return GpuVendor.Microsoft;
        }

        // 报告未带厂商或厂商未知时按显卡名称兜底识别。
        return GpuVendorDetector.FromAdapterName(gpuName);
    }

    /// <summary>字段是否带真实可用的值（排除缺失、“未知”与权限不足/采集异常占位）。</summary>
    private static bool IsUsable(HardwareField field)
    {
        if (field.IsMissing || string.Equals(field.Value, HardwareReport.UnknownText, StringComparison.Ordinal))
        {
            return false;
        }

        var status = field.EffectiveStatus;
        return status is HardwareCollectionStatus.Success or HardwareCollectionStatus.NotFound;
    }

    /// <summary>解析“8 GB / 512 MB / 8.0 GB”等容量文本为字节数，失败返回 0。</summary>
    private static long ParseCapacity(string? text)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            return 0;
        }

        var trimmed = text.Trim();
        var space = trimmed.IndexOf(' ');
        var numberPart = space > 0 ? trimmed[..space] : trimmed;
        var unitPart = space > 0 ? trimmed[(space + 1)..].Trim() : string.Empty;

        if (!double.TryParse(
                numberPart,
                System.Globalization.NumberStyles.Float,
                System.Globalization.CultureInfo.InvariantCulture,
                out var number)
            || number <= 0)
        {
            return 0;
        }

        var multiplier = unitPart.ToUpperInvariant() switch
        {
            "B" => 1d,
            "KB" => 1024d,
            "MB" => 1024d * 1024,
            "GB" => 1024d * 1024 * 1024,
            "TB" => 1024d * 1024 * 1024 * 1024,
            _ => 0d,
        };

        if (multiplier == 0)
        {
            return 0;
        }

        var bytes = number * multiplier;
        return bytes >= long.MaxValue / 2 ? 0 : (long)Math.Round(bytes);
    }

    private static string? NullIfWhiteSpace(string? text)
        => string.IsNullOrWhiteSpace(text) ? null : text;
}
