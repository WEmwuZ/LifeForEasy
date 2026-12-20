namespace LifeForEasy.Core.Hardware;

/// <summary>单条物理内存模块的信息。</summary>
public sealed record MemoryModuleInfo(
    string Manufacturer,
    string PartNumber,
    long CapacityBytes,
    int SpeedMHz,
    int ConfiguredSpeedMHz,
    string MemoryType,
    string BankLabel,
    string DeviceLocator);

/// <summary>内存整体信息：总容量、通道数、插槽占用与逐条模块。</summary>
public sealed record MemoryInfo(
    long TotalBytes,
    int TotalSlots,
    int PopulatedSlots,
    int ChannelCount,
    IReadOnlyList<MemoryModuleInfo> Modules);
