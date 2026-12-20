namespace LifeForEasy.Core.Hardware;

/// <summary>
/// 单台显示器的 EDID 识别信息。字段缺失时为空串。
/// </summary>
/// <param name="Manufacturer">EDID 厂商三字母码（PNP ID）。</param>
/// <param name="Model">显示器型号（UserFriendlyName，缺失时退回产品代码）。</param>
/// <param name="SerialNumber">EDID 序列号。</param>
/// <param name="ManufacturedDate">生产日期（yyyy-MM-dd）。</param>
/// <param name="ConnectionType">连接方式，例如 HDMI / DisplayPort。</param>
/// <param name="EdidId">EDID 实例标识。</param>
public sealed record MonitorInfo(
    string Manufacturer,
    string Model,
    string SerialNumber,
    string ManufacturedDate,
    string ConnectionType,
    string EdidId);
