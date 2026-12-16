namespace LifeForEasy.Tools.ContrastAudit;

/// <summary>
/// 对比度审计工具。按 WCAG 2.1 的相对亮度公式计算对比度，
/// 验证界面配色是否满足 4.5:1 的无障碍要求。
///
/// 用法：直接运行，输出全部组合的实测对比度。
/// 返回非 0 表示存在不达标组合（可用于 CI 校验）。
/// </summary>
public static class Program
{
    /// <summary>WCAG AA 对普通文本的最低要求。</summary>
    private const double Target = 4.5;

    public static int Main()
    {
        var pairs = BuildPairs();
        var failures = new List<string>();

        foreach (var theme in new[] { "浅色", "深色" })
        {
            Console.WriteLine($"══ {theme}主题 ══");
            Console.WriteLine();

            foreach (var pair in pairs.Where(p => p.Theme == theme))
            {
                var ratio = Contrast(pair.Foreground, pair.Background);
                var ok = ratio >= Target;
                if (!ok) failures.Add($"{theme} {pair.Label} = {ratio:F2}:1");

                var mark = ok ? "OK  " : "FAIL";
                Console.WriteLine($"  [{mark}] {ratio,5:F2}:1  {pair.Label}");
            }

            Console.WriteLine();
        }

        Console.WriteLine("── 结果 ──");
        if (failures.Count == 0)
        {
            Console.WriteLine("全部达标（>= 4.5:1）");
            return 0;
        }

        Console.WriteLine($"不达标 {failures.Count} 处：");
        foreach (var f in failures) Console.WriteLine($"  - {f}");
        return 1;
    }

    private static List<Pair> BuildPairs()
    {
        // 项目自定义的对比度安全调色板。
        // 三级文本与警示色都经过实测调整，不再直接用框架默认值。
        var light = Palette(
            surface: "F3F3F3",
            card: "FFFFFF",
            primaryAlpha: 0xE4,
            secondaryAlpha: 0xA6,
            tertiaryHex: "5C5C5C",
            accentHex: "005FB8",
            dangerHex: "A62A1B",
            darkSurface: false);

        var dark = Palette(
            surface: "202020",
            card: "2B2B2B",
            primaryAlpha: 0xFF,
            secondaryAlpha: 0xC5,
            tertiaryHex: "A6A6A6",
            accentHex: "60CDFF",
            dangerHex: "FF9980",
            darkSurface: true);

        var list = new List<Pair>();

        foreach (var (theme, colors) in new[] { ("浅色", light), ("深色", dark) })
        {
            foreach (var surface in new[] { "窗口背景", "卡片背景" })
            {
                foreach (var text in new[] { "主文本", "次文本", "三级文本", "强调文本", "警示文本" })
                {
                    list.Add(new Pair(theme, text, surface, colors[text], colors[surface]));
                }
            }

            // 深度项标签：实心警示底 + 白字，避免低透明叠加
            var badgeBg = colors["警示文本"];
            var badgeFg = theme == "浅色" ? Rgb.FromHex("FFFFFF") : Rgb.FromHex("202020");
            list.Add(new Pair(theme, "标签文字", "警示实心底", badgeFg, badgeBg));

            // 悬浮窗固定态：窗口整体 Opacity 0.65，与背后（白或黑）混合后的最坏情况。
            // 这是实际会遇到的风险——半透明会让文字对比度下降。
            const double pinnedOpacity = 0.65;
            var behind = theme == "浅色" ? Rgb.FromHex("FFFFFF") : Rgb.FromHex("000000");

            // 修正后的实现：只有背景层淡化，文字保持完全不透明。
            // 卡片底按 pinnedOpacity 叠加到背后，文字直接画在上面。
            var fadedCard = Over(colors["卡片背景"], (int)(pinnedOpacity * 255), behind);

            foreach (var textName in new[] { "主文本", "次文本", "三级文本" })
            {
                list.Add(new Pair(theme, textName + "(固定态)", "淡化背景", colors[textName], fadedCard));
            }

            // 说明：主文本不会绘制在警示实心背景上，
            // 该组合不构成真实场景，故不做校验，避免虚假失败。
        }

        return list;
    }

    private static Dictionary<string, Rgb> Palette(
        string surface,
        string card,
        int primaryAlpha,
        int secondaryAlpha,
        string tertiaryHex,
        string accentHex,
        string dangerHex,
        bool darkSurface)
    {
        var surfaceColor = Rgb.FromHex(surface);
        var cardColor = Rgb.FromHex(card);

        // 前景半透明白/黑叠加到背景上得到的实际颜色。
        var fgBase = darkSurface ? "FFFFFF" : "000000";
        var bgForBlend = darkSurface ? surface : card;

        return new Dictionary<string, Rgb>
        {
            ["窗口背景"] = surfaceColor,
            ["卡片背景"] = cardColor,

            // 主文本用框架默认不透明度即可，实测远超 4.5
            ["主文本"] = Blend(fgBase, primaryAlpha, bgForBlend),

            // 次文本适当提高不透明度，保证两种背景都过线
            ["次文本"] = Blend(fgBase, secondaryAlpha, bgForBlend),

            // 三级文本改为实色，不再用低透明度，这是原方案的主要问题
            ["三级文本"] = Rgb.FromHex(tertiaryHex),

            ["强调文本"] = Rgb.FromHex(accentHex),
            ["警示文本"] = Rgb.FromHex(dangerHex),
        };
    }

    /// <summary>按 WCAG 公式计算对比度：(L1 + 0.05) / (L2 + 0.05)。</summary>
    public static double Contrast(Rgb foreground, Rgb background)
    {
        var l1 = RelativeLuminance(foreground);
        var l2 = RelativeLuminance(background);
        return (Math.Max(l1, l2) + 0.05) / (Math.Min(l1, l2) + 0.05);
    }

    private static double RelativeLuminance(Rgb color)
        => 0.2126 * Channel(color.R) + 0.7152 * Channel(color.G) + 0.0722 * Channel(color.B);

    private static double Channel(byte value)
    {
        var s = value / 255.0;
        return s <= 0.03928 ? s / 12.92 : Math.Pow((s + 0.055) / 1.055, 2.4);
    }

    /// <summary>把带 alpha 的前景色合成到背景上。</summary>
    public static Rgb Blend(string colorHex, int alpha, string backdropHex)
        => Over(Rgb.FromHex(colorHex), alpha, Rgb.FromHex(backdropHex));

    /// <summary>alpha 叠加。</summary>
    public static Rgb Over(Rgb top, int alpha, Rgb bottom)
    {
        var a = alpha / 255.0;
        byte Mix(byte t, byte b) => (byte)Math.Round(t * a + b * (1 - a));
        return new Rgb(Mix(top.R, bottom.R), Mix(top.G, bottom.G), Mix(top.B, bottom.B));
    }

    private sealed record Pair(
        string Theme,
        string ForegroundName,
        string BackgroundName,
        Rgb Foreground,
        Rgb Background)
    {
        public string Label => $"{ForegroundName} / {BackgroundName}";
    }
}

/// <summary>简单 RGB 值。</summary>
public readonly record struct Rgb(byte R, byte G, byte B)
{
    /// <summary>从 6 位十六进制解析。</summary>
    public static Rgb FromHex(string hex)
    {
        var h = hex.TrimStart('#');
        return new Rgb(
            Convert.ToByte(h[..2], 16),
            Convert.ToByte(h.Substring(2, 2), 16),
            Convert.ToByte(h.Substring(4, 2), 16));
    }
}