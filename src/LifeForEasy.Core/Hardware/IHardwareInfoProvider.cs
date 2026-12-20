namespace LifeForEasy.Core.Hardware;

/// <summary>
/// 硬件信息接口。统一返回 system / board / memory / display / firmware / security
/// 六个同级分组，供硬件信息页直接展示。
///
/// 与 <see cref="IHardwareDetector"/> 的关系：探测快照是数据源，
/// 本接口是它的统一分组视图。许可门控同样适用：未获允许时返回
/// <see cref="HardwareReport.Empty"/>（分组齐全、字段全空）。
/// </summary>
public interface IHardwareInfoProvider
{
    /// <summary>返回一次硬件信息分组报告。单项读取失败只产生空字段，不抛异常。</summary>
    HardwareReport GetReport();
}
