namespace LifeForEasy.App.WinUI.Services;

/// <summary>分类标签的图标。优化功能页标签与 OOBE 兴趣弹窗共用，避免两处不一致。</summary>
public static class CategoryTags
{
    /// <summary>按分类 Id 取对应图标。</summary>
    public static string EmojiFor(string categoryId) => categoryId switch
    {
        "Appearance" => "🎨",
        "Performance" => "⚡",
        "Privacy" => "🔒",
        "Storage" => "💾",
        "DeepSystem" => "🔧",
        _ => "✨",
    };
}
