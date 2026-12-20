namespace LifeForEasy.Core.Hardware;

/// <summary>
/// 主板信息。字段缺失时为空串。
/// </summary>
/// <param name="Manufacturer">主板厂商，来自 Win32_BaseBoard.Manufacturer。</param>
/// <param name="Product">主板型号，来自 Win32_BaseBoard.Product。</param>
/// <param name="Version">主板版本，来自 Win32_BaseBoard.Version。</param>
/// <param name="Sku">主板 SKU，来自 Win32_ComputerSystemProduct.SKU / Win32_BaseBoard.SKU。</param>
/// <param name="SerialNumber">主板序列号，来自 Win32_BaseBoard.SerialNumber。</param>
public sealed record MainboardInfo(
    string Manufacturer,
    string Product,
    string Version,
    string Sku = "",
    string SerialNumber = "")
{
    /// <summary>是否读到任何有效字段。</summary>
    public bool HasData
        => !string.IsNullOrWhiteSpace(Manufacturer)
           || !string.IsNullOrWhiteSpace(Product)
           || !string.IsNullOrWhiteSpace(Version)
           || !string.IsNullOrWhiteSpace(Sku)
           || !string.IsNullOrWhiteSpace(SerialNumber);
}
