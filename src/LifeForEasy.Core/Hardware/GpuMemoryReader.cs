using System.Runtime.InteropServices;
using Microsoft.Win32;

namespace LifeForEasy.Core.Hardware;

/// <summary>DXGI 报告的单个适配器显存信息。</summary>
internal sealed record DxgiAdapterMemory(
    string Description,
    int VendorId,
    int DeviceId,
    long DedicatedVideoMemoryBytes,
    long SharedSystemMemoryBytes,
    uint Flags);

/// <summary>
/// 显卡专用显存读取。
///
/// 重要约束（勿改回）：
///   - 不使用 WMI Win32_VideoController.AdapterRAM：它是 32 位字段，
///     超过 4GB 的显卡会得到 0xFFE00000 之类的截断值；
///   - 不使用 DXGI 的 SharedSystemMemory，也不使用 WMI 的共享内存：
///     那是系统内存，不是显卡专用显存；
///   - 首选 DXGI IDXGIAdapter1::GetDesc1 的 DedicatedVideoMemory（运行时驱动接口，真实专用显存）；
///   - 次选驱动在注册表写入的 HardwareInformation.qwMemorySize（REG_QWORD 64 位值）；
///   - 两者都存在时交叉校验：差值在 10% 内视为一致，采用 DXGI 运行时值。
/// </summary>
internal static class GpuMemoryReader
{
    private static readonly Guid Factory1Iid = new("770aae78-f26f-4dba-a829-253c83d1b387");
    private const int DxgiErrorNotFound = unchecked((int)0x887A0002);
    private const uint AdapterFlagSoftware = 2;

    /// <summary>读取所有非软件适配器的 DXGI 专用显存。失败返回空列表，不抛异常。</summary>
    public static IReadOnlyList<DxgiAdapterMemory> ReadDxgiAdapters()
    {
        var result = new List<DxgiAdapterMemory>();
        if (IntPtr.Size != 8)
        {
            // DXGI_ADAPTER_DESC1 的 SIZE_T 字段按指针宽度布局，本应用为 x64。
            return result;
        }

        var factory = IntPtr.Zero;
        try
        {
            var iid = Factory1Iid;
            var hr = CreateDXGIFactory1(ref iid, out factory);
            if (hr < 0 || factory == IntPtr.Zero)
            {
                return result;
            }

            var factoryVtbl = Marshal.ReadIntPtr(factory);
            var enumAdapters = Marshal.GetDelegateForFunctionPointer<EnumAdapters1Delegate>(
                Marshal.ReadIntPtr(factoryVtbl, 12 * IntPtr.Size));

            for (uint index = 0; index < 64; index++)
            {
                var adapter = IntPtr.Zero;
                hr = enumAdapters(factory, index, out adapter);
                if (hr == DxgiErrorNotFound)
                {
                    break;
                }

                if (hr < 0 || adapter == IntPtr.Zero)
                {
                    break;
                }

                try
                {
                    var adapterVtbl = Marshal.ReadIntPtr(adapter);
                    var getDesc = Marshal.GetDelegateForFunctionPointer<GetDesc1Delegate>(
                        Marshal.ReadIntPtr(adapterVtbl, 10 * IntPtr.Size));

                    var buffer = Marshal.AllocHGlobal(512);
                    try
                    {
                        if (getDesc(adapter, buffer) < 0)
                        {
                            continue;
                        }

                        // DXGI_ADAPTER_DESC1（x64）字段偏移：
                        // 0 Description[128] (256 bytes), 256 VendorId, 260 DeviceId,
                        // 264 SubSysId, 268 Revision, 272 DedicatedVideoMemory,
                        // 280 DedicatedSystemMemory, 288 SharedSystemMemory,
                        // 296 AdapterLuid(8), 304 Flags。
                        var description = Marshal.PtrToStringUni(buffer, 128)?.TrimEnd('\0').Trim() ?? string.Empty;
                        var vendorId = Marshal.ReadInt32(buffer, 256);
                        var deviceId = Marshal.ReadInt32(buffer, 260);
                        var dedicated = Marshal.ReadInt64(buffer, 272);
                        var shared = Marshal.ReadInt64(buffer, 288);
                        var flags = unchecked((uint)Marshal.ReadInt32(buffer, 304));

                        if ((flags & AdapterFlagSoftware) != 0)
                        {
                            // 软件渲染适配器（例如 Microsoft Basic Render Driver）没有真实专用显存。
                            continue;
                        }

                        result.Add(new DxgiAdapterMemory(
                            description,
                            vendorId,
                            deviceId,
                            dedicated > 0 ? dedicated : 0,
                            shared > 0 ? shared : 0,
                            flags));
                    }
                    finally
                    {
                        Marshal.FreeHGlobal(buffer);
                    }
                }
                finally
                {
                    Marshal.Release(adapter);
                }
            }
        }
        catch (Exception ex) when (ex is DllNotFoundException
                                       or EntryPointNotFoundException
                                       or BadImageFormatException
                                       or MarshalDirectiveException
                                       or AccessViolationException)
        {
            // DXGI 不可用时回退到驱动注册表值。
        }
        catch (Exception ex) when (ex is System.Runtime.InteropServices.COMException or InvalidOperationException)
        {
            // 同样回退。
        }
        finally
        {
            if (factory != IntPtr.Zero)
            {
                Marshal.Release(factory);
            }
        }

        return result;
    }

    /// <summary>
    /// 读取显卡驱动在注册表登记的 64 位专用显存（HardwareInformation.qwMemorySize）。
    /// 找不到匹配适配器或值无效时返回 null。绝不读取 32 位的 MemorySize/AdapterRAM。
    /// </summary>
    public static long? ReadDriverQwMemorySize(string? pnpDeviceId, string? gpuName)
    {
        try
        {
            using var classKey = Registry.LocalMachine.OpenSubKey(
                @"SYSTEM\CurrentControlSet\Control\Class\{4d36e968-e325-11ce-bfc1-08002be10318}");
            if (classKey is null)
            {
                return null;
            }

            long? nameMatch = null;
            foreach (var subKeyName in classKey.GetSubKeyNames())
            {
                if (subKeyName.Length != 4 || !subKeyName.All(char.IsDigit))
                {
                    continue;
                }

                try
                {
                    using var subKey = classKey.OpenSubKey(subKeyName);
                    if (subKey is null)
                    {
                        continue;
                    }

                    var qwValue = subKey.GetValue("HardwareInformation.qwMemorySize");
                    long requestedBytes;
                    switch (qwValue)
                    {
                        case long l:
                            requestedBytes = l;
                            break;
                        case int i when i > 0:
                            requestedBytes = i;
                            break;
                        default:
                            continue;
                    }

                    if (requestedBytes <= 0 || requestedBytes > 1024L * 1024 * 1024 * 1024)
                    {
                        // 大于 1TB 或非正数视为驱动写入的无效值。
                        continue;
                    }

                    var matchingDeviceId = subKey.GetValue("MatchingDeviceId") as string ?? string.Empty;
                    var driverDesc = subKey.GetValue("DriverDesc") as string ?? string.Empty;

                    if (!string.IsNullOrWhiteSpace(pnpDeviceId)
                        && matchingDeviceId.Length > 0
                        && (pnpDeviceId.StartsWith(matchingDeviceId, StringComparison.OrdinalIgnoreCase)
                            || matchingDeviceId.StartsWith(pnpDeviceId, StringComparison.OrdinalIgnoreCase)))
                    {
                        return requestedBytes;
                    }

                    if (!string.IsNullOrWhiteSpace(gpuName)
                        && string.Equals(driverDesc.Trim(), gpuName.Trim(), StringComparison.OrdinalIgnoreCase))
                    {
                        nameMatch ??= requestedBytes;
                    }
                }
                catch (Exception ex) when (ex is IOException
                                               or UnauthorizedAccessException
                                               or System.Security.SecurityException)
                {
                    // 单个子键读不到时继续找其它适配器。
                }
            }

            return nameMatch;
        }
        catch (Exception ex) when (ex is IOException
                                       or UnauthorizedAccessException
                                       or System.Security.SecurityException)
        {
            return null;
        }
    }

    [DllImport("dxgi.dll", ExactSpelling = true, PreserveSig = true)]
    private static extern int CreateDXGIFactory1(ref Guid riid, out IntPtr ppFactory);

    [UnmanagedFunctionPointer(CallingConvention.StdCall)]
    private delegate int EnumAdapters1Delegate(IntPtr self, uint adapter, out IntPtr ppAdapter);

    [UnmanagedFunctionPointer(CallingConvention.StdCall)]
    private delegate int GetDesc1Delegate(IntPtr self, IntPtr pDesc);
}
