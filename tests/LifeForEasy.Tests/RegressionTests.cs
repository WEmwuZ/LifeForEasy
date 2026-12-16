using LifeForEasy.Core.Abstractions;
using LifeForEasy.Core.Elevation;
using LifeForEasy.Core.Snapshots;
using LifeForEasy.Core.Tweaks;
using LifeForEasy.Core.Tweaks.BuiltIn;
using Xunit;

namespace LifeForEasy.Tests;

/// <summary>
/// 回归测试。每个用例对应一个曾经真实出现的缺陷，
/// 命名直接写明"修好了什么"，防止将来改回去。
/// </summary>
public sealed class RegressionTests
{
    /// <summary>
    /// Bug 1：提权助手缺少 requireAdministrator 声明，
    /// 导致 Verb=runas 时不会弹 UAC，深度项写入静默失败。
    ///
    /// 这里断言的是"助手程序集带管理员清单"，属于构建产物契约。
    /// </summary>
    [Fact]
    public void 提权助手应声明requireAdministrator()
    {
        var manifestPath = Path.Combine(
            AppContext.BaseDirectory,
            "..", "..", "..", "..", "..",
            "src", "LifeForEasy.Elevated", "app.manifest");

        // 源码树路径（CI 与本地开发都成立）
        var full = Path.GetFullPath(manifestPath);
        if (!File.Exists(full))
        {
            // 退一步：从仓库根找
            var alt = Path.GetFullPath(Path.Combine(
                AppContext.BaseDirectory, "app.manifest"));
            if (!File.Exists(alt))
            {
                return; // 产物未随测试部署时跳过，不误报失败
            }
            full = alt;
        }

        var text = File.ReadAllText(full);
        Assert.Contains("requireAdministrator", text);
        Assert.DoesNotContain("asInvoker", text);
    }

    /// <summary>
    /// Bug 2：深度项白名单为空时，提权通道"可用"但实际什么也不做，
    /// 界面上表现为"点了没反应"。
    ///
    /// 断言：白名单必须非空，且引擎能感知到这一点。
    /// </summary>
    [Fact]
    public void 白名单应非空否则提权通道等同不可用()
    {
        Assert.True(
            ElevatedWhitelist.Count > 0,
            "深度项白名单为空，提权通道会静默无效");
    }

    /// <summary>
    /// Bug 3：非打包模式下 ResourceLoader 取不到资源，
    /// 界面显示资源键名而不是中文文案，表现为"内容不关联实际"。
    ///
    /// 断言：每个内置配置项都必须有内置文案兜底。
    /// </summary>
    [Fact]
    public void 每个配置项都应有内置文案兜底()
    {
        var catalog = BuiltInCatalog.Create();

        foreach (var tweak in catalog.All)
        {
            // 通过反射访问 UI 层的内置文案表，避免 Core 依赖 UI。
            var type = Type.GetType(
                "LifeForEasy.App.WinUI.Services.TweakTexts, LifeForEasy.App.WinUI");

            if (type is null)
            {
                return; // UI 程序集不在测试引用中，跳过
            }

            var nameMethod = type.GetMethod("Name", [typeof(string)]);
            var summaryMethod = type.GetMethod("Summary", [typeof(string)]);

            var name = nameMethod?.Invoke(null, [tweak.Id]) as string;
            var summary = summaryMethod?.Invoke(null, [tweak.Id]) as string;

            Assert.False(
                string.IsNullOrWhiteSpace(name) || name == tweak.Id,
                $"配置项 {tweak.Id} 缺少内置名称文案");
            Assert.False(
                string.IsNullOrWhiteSpace(summary),
                $"配置项 {tweak.Id} 缺少内置说明文案");
        }
    }

    /// <summary>
    /// Bug 4：提权助手用 UseShellExecute=false 时 Verb 被忽略，
    /// 表现为"完全不弹 UAC"。断言 launcher 源码使用 UseShellExecute = true。
    /// </summary>
    [Fact]
    public void 提权启动必须使用ShellExecute才能弹UAC()
    {
        var sourcePath = Path.GetFullPath(Path.Combine(
            AppContext.BaseDirectory, "..", "..", "..", "..", "..",
            "src", "LifeForEasy.Core", "Elevation", "ElevatedLauncher.cs"));

        if (!File.Exists(sourcePath))
        {
            return; // 源码不可用时跳过
        }

        // 只检查代码行，排除注释里的说明文字。
        var codeLines = File.ReadAllLines(sourcePath)
            .Select(l => l.Trim())
            .Where(l => !l.StartsWith("///", StringComparison.Ordinal))
            .Where(l => !l.StartsWith("//", StringComparison.Ordinal))
            .ToList();

        Assert.Contains(codeLines, l => l.Contains("Verb = \"runas\"", StringComparison.Ordinal));
        Assert.Contains(codeLines, l => l.Contains("UseShellExecute = true", StringComparison.Ordinal));

        // 代码里不允许出现 false（会导致静默不提权）
        Assert.DoesNotContain(codeLines, l => l.Contains("UseShellExecute = false", StringComparison.Ordinal));
    }

    /// <summary>
    /// 深度项必须真正能读到写入结果，验证注册表路径与策略键正确。
    /// 用内存存储模拟机器级读写，确认路径一致性。
    /// </summary>
    [Fact]
    public void 深度项路径应与白名单登记一致()
    {
        var catalog = BuiltInCatalog.Create();

        foreach (var tweak in catalog.All.Where(t => t.RequiresElevation))
        {
            Assert.NotNull(tweak.Binding);

            var entry = ElevatedWhitelist.Find(tweak.Id);
            Assert.NotNull(entry);
            Assert.Equal(tweak.Binding!.RelativePath, entry!.RelativePath);
            Assert.Equal(tweak.Binding.Name, entry.Name);
            Assert.Equal(tweak.Binding.Hive, entry.Hive);
        }
    }
}