namespace LifeForEasy.Core.Tweaks;

/// <summary>磁贴右键菜单的直属操作类型。全部平铺，没有二级子菜单。</summary>
public enum TileContextActionKind
{
    Execute,
    Revert,
    Separator,
    Favorite,
    Hide,
}

/// <summary>磁贴右键菜单的一项。纯数据，由界面层映射为直接添加到 MenuFlyout 的控件。</summary>
public sealed record TileContextAction(
    TileContextActionKind Kind,
    string Text,
    string Glyph,
    bool IsEnabled)
{
    public bool IsSeparator => Kind == TileContextActionKind.Separator;
}

/// <summary>
/// 磁贴右键菜单的纯逻辑模型：一次性给出完整的直属 MenuFlyoutItem 序列
/// （立即执行 / 还原 / 分隔线 / 收藏或取消收藏 / 隐藏）。
/// 不产生子菜单；「还原」的可用性由是否存在可回滚快照决定。
/// 所有磁贴（包括完整右键菜单磁贴）使用同一套直属项，没有一次性触发专用项。
/// </summary>
public static class TileContextMenu
{
    public static IReadOnlyList<TileContextAction> Build(bool canRevert, bool isFavorite)
    {
        return
        [
            new(TileContextActionKind.Execute, "立即执行", "\uE768", true),
            new(TileContextActionKind.Revert, "还原", "\uE7A7", canRevert),
            new(TileContextActionKind.Separator, string.Empty, string.Empty, false),
            new(TileContextActionKind.Favorite, isFavorite ? "取消收藏" : "收藏此磁贴", "\uE734", true),
            new(TileContextActionKind.Hide, "隐藏此磁贴", "\uE890", true),
        ];
    }
}
