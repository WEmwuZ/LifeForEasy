using System.Management;
using LifeForEasy.Core.Hardware;

namespace LifeForEasy.Core.Guides;

/// <summary>
/// 真实 Windows 只读显卡探测：WMI Win32_VideoController / Win32_PnPEntity、
/// 注册表 Display Class、三处卸载键、固定目录、AppModel Repository 包注册与开始菜单快捷方式名。
/// 不写注册表、不启动进程、不提权、不直读 Program Files\WindowsApps；任何来源失败都折叠进快照。
/// </summary>
public sealed class WindowsGpuProbe : IGpuProbe
{
    private const string DisplayClassPath =
        @"SYSTEM\CurrentControlSet\Control\Class\{4d36e968-e325-11ce-bfc1-08002be10318}";

    private const string AppModelPackagesPath =
        @"Software\Classes\Local Settings\Software\Microsoft\Windows\CurrentVersion\AppModel\Repository\Packages";

    private const string UninstallPath =
        @"SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall";

    private const string UninstallWowPath =
        @"SOFTWARE\WOW6432Node\Microsoft\Windows\CurrentVersion\Uninstall";

    /// <inheritdoc />
    public GpuProbeSnapshot Collect()
    {
        var failed = new List<GpuProbeSource>();
        var wmiAdapters = new List<RawDisplayAdapter>();
        var pnpDevices = new List<RawPnpDevice>();
        var wmiOutcome = ReadVideoControllers(wmiAdapters);
        if (wmiOutcome == GpuProbeOutcome.Success
            && wmiAdapters.Any(a => IsBasicDisplayName(a.Name) || a.ConfigManagerErrorCode == 28))
        {
            // 仅在有缺驱动迹象时查 PnP 辅证，读失败不影响主结论。
            ReadPnpDevices(pnpDevices);
        }

        var registryAdapters = new List<RawRegistryAdapter>();
        var registryOutcome = ReadRegistryAdapters(registryAdapters);
        if (registryOutcome != GpuProbeOutcome.Success)
        {
            failed.Add(GpuProbeSource.Registry);
        }

        if (wmiOutcome == GpuProbeOutcome.AccessDenied)
        {
            failed.Add(GpuProbeSource.Wmi);
        }

        var uninstall = ReadUninstallEntries();
        if (!uninstall.Success)
        {
            failed.Add(GpuProbeSource.UninstallRegistry);
        }

        var paths = new List<string>();
        if (!CollectExistingPaths(paths))
        {
            failed.Add(GpuProbeSource.FileSystem);
        }

        var shortcuts = new List<string>();
        if (!CollectStartMenu(shortcuts))
        {
            failed.Add(GpuProbeSource.StartMenu);
        }

        var families = new List<string>();
        var roots = new List<string>();
        if (!CollectAppModel(families, roots))
        {
            failed.Add(GpuProbeSource.AppModelRepository);
        }

        return new GpuProbeSnapshot(
            wmiAdapters,
            pnpDevices,
            registryAdapters,
            wmiOutcome,
            registryOutcome,
            uninstall.Entries,
            paths,
            shortcuts,
            families,
            roots,
            failed);
    }

    private static bool IsBasicDisplayName(string? name)
        => !string.IsNullOrWhiteSpace(name)
           && (name.Contains("BASIC DISPLAY", StringComparison.OrdinalIgnoreCase)
               || name.Contains("基本显示适配器", StringComparison.Ordinal));

    // ── WMI ───────────────────────────────────────────────

    private static GpuProbeOutcome ReadVideoControllers(List<RawDisplayAdapter> output)
    {
        try
        {
            using var searcher = new ManagementObjectSearcher(
                "SELECT Name, PNPDeviceID, DriverVersion, DriverDate, ConfigManagerErrorCode, Status, " +
                "Availability, InstalledDisplayDrivers, InfFilename FROM Win32_VideoController");

            foreach (ManagementBaseObject obj in searcher.Get())
            {
                using (obj)
                {
                    output.Add(new RawDisplayAdapter(
                        obj["Name"]?.ToString()?.Trim(),
                        obj["PNPDeviceID"]?.ToString(),
                        obj["DriverVersion"]?.ToString(),
                        obj["DriverDate"]?.ToString(),
                        ReadInt(obj["ConfigManagerErrorCode"]),
                        obj["Status"]?.ToString(),
                        ReadInt(obj["Availability"]),
                        obj["InstalledDisplayDrivers"]?.ToString(),
                        obj["InfFilename"]?.ToString()));
                }
            }

            return GpuProbeOutcome.Success;
        }
        catch (ManagementException ex) when (ex.ErrorCode == ManagementStatus.AccessDenied
                                             || ex.ErrorCode == ManagementStatus.PrivilegeNotHeld)
        {
            return GpuProbeOutcome.AccessDenied;
        }
        catch (UnauthorizedAccessException)
        {
            return GpuProbeOutcome.AccessDenied;
        }
        catch (Exception ex) when (ex is FileNotFoundException or FileLoadException or TypeLoadException
                                   or BadImageFormatException)
        {
            return GpuProbeOutcome.ComponentUnavailable;
        }
        catch (Exception)
        {
            return GpuProbeOutcome.QueryFailed;
        }
    }

    private static void ReadPnpDevices(List<RawPnpDevice> output)
    {
        try
        {
            using var searcher = new ManagementObjectSearcher(
                "SELECT Name, PNPDeviceID, ConfigManagerErrorCode, Status FROM Win32_PnPEntity " +
                "WHERE ConfigManagerErrorCode = 28");

            foreach (ManagementBaseObject obj in searcher.Get())
            {
                using (obj)
                {
                    output.Add(new RawPnpDevice(
                        obj["Name"]?.ToString()?.Trim(),
                        obj["PNPDeviceID"]?.ToString(),
                        ReadInt(obj["ConfigManagerErrorCode"]),
                        obj["Status"]?.ToString()));
                }
            }
        }
        catch (Exception)
        {
            // 辅助证据读取失败：直接忽略，由规则层退回保守判定。
        }
    }

    private static int? ReadInt(object? value)
    {
        try
        {
            return value is null ? null : Convert.ToInt32(value, System.Globalization.CultureInfo.InvariantCulture);
        }
        catch (Exception)
        {
            return null;
        }
    }

    private static string? ReadStringValue(Microsoft.Win32.RegistryKey key, string name)
    {
        try
        {
            var value = key.GetValue(name, null, Microsoft.Win32.RegistryValueOptions.DoNotExpandEnvironmentNames);
            return value switch
            {
                string s => s,
                string[] arr when arr.Length > 0 => arr[0],
                byte[] => null, // 容忍二进制值，不强制转换
                _ => null,
            };
        }
        catch (Exception)
        {
            return null;
        }
    }

    // ── 注册表 Display Class ──────────────────────────────

    private static GpuProbeOutcome ReadRegistryAdapters(List<RawRegistryAdapter> output)
    {
        try
        {
            using var classKey = Microsoft.Win32.Registry.LocalMachine.OpenSubKey(DisplayClassPath, writable: false);
            if (classKey is null)
            {
                // 键不存在不等于权限问题，但也不足以判定：按失败处理（不产出 Missing）。
                return GpuProbeOutcome.QueryFailed;
            }

            foreach (var name in classKey.GetSubKeyNames())
            {
                if (name.Length != 4 || !name.All(char.IsAsciiDigit))
                {
                    continue;
                }

                try
                {
                    using var instance = classKey.OpenSubKey(name, writable: false);
                    if (instance is null)
                    {
                        continue;
                    }

                    var desc = ReadStringValue(instance, "DriverDesc");
                    var provider = ReadStringValue(instance, "ProviderName");
                    var version = ReadStringValue(instance, "DriverVersion");
                    var date = ReadStringValue(instance, "DriverDate");
                    var inf = ReadStringValue(instance, "InfPath");
                    var infSection = ReadStringValue(instance, "InfSection");
                    var match = ReadStringValue(instance, "MatchingDeviceId");
                    var release = ReadStringValue(instance, "ReleaseVersion");

                    output.Add(new RawRegistryAdapter(
                        name, desc, provider, version, date, inf, infSection, match, release,
                        DriverFilesPresent: !string.IsNullOrWhiteSpace(inf)));
                }
                catch (Exception)
                {
                    // 单个实例键读取失败：跳过该实例，不中断其它实例。
                }
            }

            return GpuProbeOutcome.Success;
        }
        catch (Exception ex) when (ex is System.Security.SecurityException or UnauthorizedAccessException)
        {
            return GpuProbeOutcome.AccessDenied;
        }
        catch (Exception)
        {
            return GpuProbeOutcome.QueryFailed;
        }
    }

    // ── 卸载键 ────────────────────────────────────────────

    private static (bool Success, List<InstalledSoftwareEntry> Entries) ReadUninstallEntries()
    {
        var entries = new List<InstalledSoftwareEntry>();
        var allOk = true;

        void ReadHive(Microsoft.Win32.RegistryKey hive, string path)
        {
            try
            {
                using var root = hive.OpenSubKey(path, writable: false);
                if (root is null)
                {
                    return;
                }

                foreach (var sub in root.GetSubKeyNames())
                {
                    try
                    {
                        using var item = root.OpenSubKey(sub, writable: false);
                        if (item is null)
                        {
                            continue;
                        }

                        var displayName = ReadStringValue(item, "DisplayName");
                        if (string.IsNullOrWhiteSpace(displayName))
                        {
                            continue;
                        }

                        entries.Add(new InstalledSoftwareEntry(
                            displayName?.Trim(),
                            ReadStringValue(item, "Publisher")?.Trim(),
                            ReadStringValue(item, "DisplayVersion")?.Trim(),
                            ReadStringValue(item, "InstallLocation")?.Trim(),
                            GpuProbeSource.UninstallRegistry));
                    }
                    catch (Exception)
                    {
                        // 单项失败：保守记为来源失败（避免把 Unknown 降为 Missing）。
                        allOk = false;
                    }
                }
            }
            catch (Exception)
            {
                allOk = false;
            }
        }

        ReadHive(Microsoft.Win32.Registry.LocalMachine, UninstallPath);
        ReadHive(Microsoft.Win32.Registry.LocalMachine, UninstallWowPath);
        ReadHive(Microsoft.Win32.Registry.CurrentUser, UninstallPath);

        return (allOk, entries);
    }

    // ── 固定目录 ──────────────────────────────────────────

    private static bool CollectExistingPaths(List<string> output)
    {
        var ok = true;
        var programFiles = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles);
        var programFilesX86 = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86);
        var programData = Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData);
        var localAppData = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);

        void AddIfExists(string? path)
        {
            try
            {
                if (!string.IsNullOrWhiteSpace(path) && File.Exists(path))
                {
                    output.Add(path);
                }
            }
            catch (Exception)
            {
                // 单个路径枚举失败：按来源失败处理。
                ok = false;
            }
        }

        void AddDirExes(string? dir, string pattern)
        {
            try
            {
                if (string.IsNullOrWhiteSpace(dir) || !Directory.Exists(dir))
                {
                    return;
                }

                foreach (var file in Directory.EnumerateFiles(dir, pattern, SearchOption.TopDirectoryOnly))
                {
                    output.Add(file);
                }
            }
            catch (Exception)
            {
                ok = false;
            }
        }

        if (!string.IsNullOrWhiteSpace(programFiles))
        {
            AddIfExists(Path.Combine(programFiles, "NVIDIA Corporation", "NVIDIA App", "CEF", "NVIDIA App.exe"));
            AddIfExists(Path.Combine(programFiles, "NVIDIA Corporation", "Control Panel Client", "nvcplui.exe"));
            AddIfExists(Path.Combine(programFiles, "NVIDIA Corporation", "NVIDIA GeForce Experience", "NVIDIA GeForce Experience.exe"));
            AddIfExists(Path.Combine(programFiles, "AMD", "CNext", "CNext", "RadeonSoftware.exe"));
            AddIfExists(Path.Combine(programFiles, "AMD", "CIM", "Bin64", "AMDSoftwareInstaller.exe"));
            AddIfExists(Path.Combine(programFiles, "AMD", "AMDInstallManager", "AMDInstallManager.exe"));
            AddIfExists(Path.Combine(programFiles, "ATI Technologies", "ATI.ACE", "Core-Static", "ccc.exe"));
            AddDirExes(Path.Combine(programFiles, "Intel", "Intel Graphics Software"), "*.exe");
            AddIfExists(Path.Combine(programFiles, "Intel", "Intel Arc Control", "ArcControl.exe"));
            AddDirExes(Path.Combine(programFiles, "Intel", "Driver and Support Assistant"), "*.exe");
        }

        if (!string.IsNullOrWhiteSpace(programFilesX86))
        {
            AddIfExists(Path.Combine(programFilesX86, "NVIDIA Corporation", "Control Panel Client", "nvcplui.exe"));
            AddIfExists(Path.Combine(programFilesX86, "ATI Technologies", "ATI.ACE", "Core-Static", "ccc.exe"));
        }

        _ = programData;
        _ = localAppData;
        return ok;
    }

    // ── 开始菜单快捷方式 ───────────────────────────────────

    private static bool CollectStartMenu(List<string> output)
    {
        var ok = true;
        var programData = Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData);
        var appData = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);

        void Enumerate(string? root)
        {
            if (string.IsNullOrWhiteSpace(root))
            {
                return;
            }

            var programs = Path.Combine(root, "Microsoft", "Windows", "Start Menu", "Programs");
            try
            {
                if (!Directory.Exists(programs))
                {
                    return;
                }

                foreach (var file in Directory.EnumerateFiles(programs, "*.lnk", SearchOption.AllDirectories))
                {
                    output.Add(Path.GetFileNameWithoutExtension(file));
                }
            }
            catch (Exception)
            {
                ok = false;
            }
        }

        Enumerate(programData);
        Enumerate(appData);
        return ok;
    }

    // ── AppModel 包注册 ────────────────────────────────────

    private static bool CollectAppModel(List<string> families, List<string> roots)
    {
        try
        {
            using var packages = Microsoft.Win32.Registry.CurrentUser.OpenSubKey(AppModelPackagesPath, writable: false);
            if (packages is null)
            {
                return true;
            }

            foreach (var name in packages.GetSubKeyNames())
            {
                families.Add(name);

                try
                {
                    using var item = packages.OpenSubKey(name, writable: false);
                    var root = ReadStringValue(item!, "PackageRootFolder");
                    if (!string.IsNullOrWhiteSpace(root))
                    {
                        // 不直接打开 WindowsApps 目录（普通用户不可列举）；只记录注册表声明的路径。
                        roots.Add(root);
                    }
                }
                catch (Exception)
                {
                    // 单个包项失败：忽略根目录，保留族名。
                }
            }

            return true;
        }
        catch (Exception)
        {
            return false;
        }
    }
}
