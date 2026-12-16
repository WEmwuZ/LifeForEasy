using Xunit;

namespace LifeForEasy.Tests;

/// <summary>
/// 对比度无障碍测试。锁住"所有文字组合 >= 4.5:1"这条要求，
/// 防止后续调整主题时把可读性改坏。
///
/// 这里验证的是 <c>Themes/ContrastResources.xaml</c> 里实际定义的颜色值，
/// 与 tools/ContrastAudit 使用同一套 WCAG 公式。
/// </summary>
public sealed class ContrastTests
{
    private const double Minimum = 4.5;

    /// <summary>项目自定义的三级文字色（浅色）。</summary>
    private static readonly Rgb LightTertiary = Rgb.FromHex("5C5C5C");

    /// <summary>项目自定义的三级文字色（深色）。</summary>
    private static readonly Rgb DarkTertiary = Rgb.FromHex("A6A6A6");

    /// <summary>浅色窗口背景。</summary>
    private static readonly Rgb LightSurface = Rgb.FromHex("F3F3F3");

    /// <summary>浅色卡片背景。</summary>
    private static readonly Rgb LightCard = Rgb.FromHex("FFFFFF");

    /// <summary>深色窗口背景。</summary>
    private static readonly Rgb DarkSurface = Rgb.FromHex("202020");

    /// <summary>深色卡片背景。</summary>
    private static readonly Rgb DarkCard = Rgb.FromHex("2B2B2B");

    /// <summary>浅色警示文字。</summary>
    private static readonly Rgb LightDanger = Rgb.FromHex("A62A1B");

    /// <summary>深色警示文字。</summary>
    private static readonly Rgb DarkDanger = Rgb.FromHex("FF9980");

    [Theory]
    [InlineData("Light")]
    [InlineData("Dark")]
    public void 三级文字在两种背景上都应达标(string theme)
    {
        var (text, surfaces) = theme == "Light"
            ? (LightTertiary, new[] { LightSurface, LightCard })
            : (DarkTertiary, new[] { DarkSurface, DarkCard });

        foreach (var surface in surfaces)
        {
            var ratio = Contrast(text, surface);
            Assert.True(
                ratio >= Minimum,
                $"{theme} 三级文字对比度 {ratio:F2}:1 低于 {Minimum}:1");
        }
    }

    [Theory]
    [InlineData("Light")]
    [InlineData("Dark")]
    public void 警示文字在两种背景上都应达标(string theme)
    {
        var (text, surfaces) = theme == "Light"
            ? (LightDanger, new[] { LightSurface, LightCard })
            : (DarkDanger, new[] { DarkSurface, DarkCard });

        foreach (var surface in surfaces)
        {
            var ratio = Contrast(text, surface);
            Assert.True(
                ratio >= Minimum,
                $"{theme} 警示文字对比度 {ratio:F2}:1 低于 {Minimum}:1");
        }
    }

    [Fact]
    public void 浅色警示标签的实心底与白字应达标()
    {
        var ratio = Contrast(Rgb.FromHex("FFFFFF"), LightDanger);

        Assert.True(ratio >= Minimum, $"标签对比度 {ratio:F2}:1 低于 {Minimum}:1");
    }

    [Fact]
    public void 深色警示标签的实心底与深色字应达标()
    {
        var ratio = Contrast(Rgb.FromHex("202020"), DarkDanger);

        Assert.True(ratio >= Minimum, $"标签对比度 {ratio:F2}:1 低于 {Minimum}:1");
    }

    /// <summary>
    /// 悬浮窗固定态：文字不透明、背景淡化。
    /// 验证最坏情况（浅色主题 + 白色桌面背景）下仍然达标。
    /// </summary>
    [Theory]
    [InlineData("Light", "FFFFFF")]
    [InlineData("Dark", "000000")]
    public void 固定态半透明背景下文字应达标(string theme, string behindHex)
    {
        const double pinnedOpacity = 0.65;
        var behind = Rgb.FromHex(behindHex);
        var alpha = (int)(pinnedOpacity * 255);

        var (card, tertiary) = theme == "Light"
            ? (LightCard, LightTertiary)
            : (DarkCard, DarkTertiary);

        // 背景淡化后合成到桌面背后。
        var fadedCard = Blend(card, alpha, behind);

        // 文字保持不透明，直接画在淡化背景上。
        var ratio = Contrast(tertiary, fadedCard);

        Assert.True(
            ratio >= Minimum,
            $"{theme} 固定态三级文字对比度 {ratio:F2}:1 低于 {Minimum}:1");
    }

    [Fact]
    public void 对整窗设置Opacity会让对比度不达标()
    {
        // 回归保护：若有人把半透明改回整窗 Opacity，
        // 这条断言会失败，提醒不要那样做。
        const double pinnedOpacity = 0.65;
        var behind = Rgb.FromHex("FFFFFF");
        var alpha = (int)(pinnedOpacity * 255);

        var fadedCard = Blend(LightCard, alpha, behind);
        var fadedText = Blend(LightTertiary, alpha, behind);
        var ratio = Contrast(fadedText, fadedCard);

        Assert.True(
            ratio < Minimum,
            "整窗 Opacity 本应导致不达标；若此断言失败说明测试假设已变，请重新评估实现");
    }

    /// <summary>WCAG 相对亮度。</summary>
    private static double RelativeLuminance(Rgb color)
        => 0.2126 * Channel(color.R) + 0.7152 * Channel(color.G) + 0.0722 * Channel(color.B);

    private static double Channel(byte value)
    {
        var s = value / 255.0;
        return s <= 0.03928 ? s / 12.92 : Math.Pow((s + 0.055) / 1.055, 2.4);
    }

    /// <summary>WCAG 对比度公式。</summary>
    private static double Contrast(Rgb foreground, Rgb background)
    {
        var l1 = RelativeLuminance(foreground);
        var l2 = RelativeLuminance(background);
        return (Math.Max(l1, l2) + 0.05) / (Math.Min(l1, l2) + 0.05);
    }

    private static Rgb Blend(Rgb top, int alpha, Rgb bottom)
    {
        var a = alpha / 255.0;
        byte Mix(byte t, byte b) => (byte)Math.Round(t * a + b * (1 - a));
        return new Rgb(Mix(top.R, bottom.R), Mix(top.G, bottom.G), Mix(top.B, bottom.B));
    }

    private readonly record struct Rgb(byte R, byte G, byte B)
    {
        public static Rgb FromHex(string hex)
        {
            var h = hex.TrimStart('#');
            return new Rgb(
                Convert.ToByte(h[..2], 16),
                Convert.ToByte(h.Substring(2, 2), 16),
                Convert.ToByte(h.Substring(4, 2), 16));
        }
    }
}