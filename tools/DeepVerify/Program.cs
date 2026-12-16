using System.Diagnostics;
using LifeForEasy.Core.Abstractions;
using LifeForEasy.Core.Elevation;
using LifeForEasy.Core.Snapshots;
using LifeForEasy.Core.Tweaks;
using LifeForEasy.Core.Tweaks.BuiltIn;

namespace LifeForEasy.Tools.DeepVerify;

/// <summary>
/// 深度项端到端验证工具。
///
/// 用途：在真实注册表上验证"检测 → 提权执行 → 回滚"整条链路，
/// 而不是只看单元测试结果。这是回答"UAC 到底会不会弹"的唯一手段。
/// </summary>
public static class Program
{
    private const string TargetPath = @"SOFTWARE\Policies\Microsoft\Windows\DataCollection";
    private const string TargetName = "AllowTelemetry";
    private const string TweakId = "DeepSystem.LimitDiagnosticData";

    public static int Main(string[] args)
    {
        var mode = args.Length > 0 ? args[0].ToLowerInvariant() : "check";

        Console.WriteLine($"当前权限: {(ElevationDiagnostics.IsCurrentProcessElevated() ? "管理员" : "普通用户")}");

        var store = new RegistryUserValueStore();
        var context = new TweakContext(store);
        var catalog = BuiltInCatalog.Create();
        // 用 SQLite 持久化快照：回滚必须在进程重启后仍有效。
        var dbPath = Path.Combine(AppContext.BaseDirectory, "verify-snapshots.db");
        var snapshots = new SqliteSnapshotStore(dbPath);
        Console.WriteLine($"快照库: {dbPath}");

        var helperCandidates = new[]
        {
            Path.Combine(AppContext.BaseDirectory, "LifeForEasy.Elevated.exe"),
            Path.GetFullPath(Path.Combine(
                AppContext.BaseDirectory, "..", "..", "..", "..", "..",
                "src", "LifeForEasy.App.WinUI", "bin", "Debug",
                "net10.0-windows10.0.26100.0", "win-x64", "LifeForEasy.Elevated.exe")),
        };

        var helperPath = helperCandidates.FirstOrDefault(File.Exists);
        if (helperPath is null)
        {
            Console.Error.WriteLine("未找到提权助手，请先构建主程序");
            return 1;
        }

        Console.WriteLine($"提权助手: {helperPath}");
        var executor = new LauncherElevatedExecutor(new ElevatedLauncher(helperPath));
        Console.WriteLine($"提权通道可用: {executor.IsAvailable}");
        Console.WriteLine($"白名单条目数: {ElevatedWhitelist.Count}");
        Console.WriteLine();

        var engine = new TweakEngine(catalog, context, snapshots, executor);
        var tweak = catalog.Find(TweakId)!;

        switch (mode)
        {
            case "check":
                return Check(store, engine, tweak);

            case "list":
                ListSnapshots(snapshots);
                return 0;

            case "apply":
                return Apply(engine, tweak);

            case "revert":
                return Revert(engine, snapshots);

            default:
                Console.Error.WriteLine("用法: DeepVerify [check|apply|revert|list]");
                return 2;
        }
    }

    private static int Check(RegistryUserValueStore store, TweakEngine engine, TweakDefinition tweak)
    {
        var raw = store.GetRaw(RegistryHive.LocalMachine, TargetPath, TargetName);
        Console.WriteLine($"[HKLM] {TargetPath}\\{TargetName}");
        Console.WriteLine($"  原始值: {raw.ToJson()} ({raw.ToDisplayText()})");

        var state = engine.DetectOne(tweak);
        Console.WriteLine($"  检测结果: {state.Kind}  当前={state.CurrentValueText}  目标={state.TargetValueText}");
        Console.WriteLine();

        var target = RawValue.Dword(1);
        if (raw.Number == target.Number)
        {
            Console.WriteLine("⚠️  当前已是目标值，引擎会判为\"已应用\"，深度项默认不勾选。");
            Console.WriteLine("   若想测试执行链路：先手动把值改成非目标值，或运行 apply。");
        }
        else
        {
            Console.WriteLine("✅ 当前非目标值，可以测试应用流程。");
        }

        return 0;
    }

    private static int Apply(TweakEngine engine, TweakDefinition tweak)
    {
        Console.WriteLine("即将执行深度项，如果当前非管理员会弹出 UAC，请点\"是\"。");
        Console.WriteLine("若 30 秒内没有任何弹窗，说明提权链路有问题。");
        Console.WriteLine();

        var sw = Stopwatch.StartNew();
        var report = engine.Apply([tweak.Id], "deep-verify");
        sw.Stop();

        Console.WriteLine($"耗时: {sw.ElapsedMilliseconds} ms");
        Console.WriteLine($"全部成功: {report.AllSucceeded}");
        Console.WriteLine($"快照 Id: {report.SnapshotId}");

        foreach (var result in report.Results)
        {
            Console.WriteLine($"  {result.TweakId}: {(result.Success ? "OK" : "失败")} {result.Message}");
        }


        return report.AllSucceeded ? 0 : 1;
    }

    private static void ListSnapshots(SqliteSnapshotStore snapshots)
    {
        var all = snapshots.All();
        Console.WriteLine($"快照总数: {all.Count}");
        foreach (var s in all)
        {
            Console.WriteLine($"  {s.Id}  {s.CreatedAt:yyyy-MM-dd HH:mm:ss}  {s.Reason}");
            Console.WriteLine($"     项数={s.Entries.Count} 已回滚={s.IsFullyReverted}");
        }
    }

    private static int Revert(TweakEngine engine, SqliteSnapshotStore snapshots)
    {
        // 从持久化库取最新未回滚快照，不依赖进程内状态。
        var snapshot = snapshots.All()
            .FirstOrDefault(s => s.HasEntries && !s.IsFullyReverted);

        if (snapshot is null)
        {
            Console.Error.WriteLine("没有可回滚的快照，请先运行 apply");
            return 1;
        }

        Console.WriteLine($"回滚快照: {snapshot.Id}");
        Console.WriteLine($"  {snapshot.CreatedAt:yyyy-MM-dd HH:mm:ss}  {snapshot.Reason}");
        Console.WriteLine("如果当前非管理员会弹出 UAC，请点\"是\"。");
        Console.WriteLine();

        var report = engine.Revert(snapshot.Id);

        Console.WriteLine($"全部成功: {report.AllSucceeded}");
        foreach (var result in report.Results)
        {
            Console.WriteLine($"  {result.TweakId}: {(result.Success ? "OK" : "失败")} {result.Message}");
        }

        return report.AllSucceeded ? 0 : 1;
    }
}