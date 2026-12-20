namespace LifeForEasy.App.WinUI.Services;

/// <summary>
/// 配置项文案的内置映射。
///
/// 为什么需要它：非打包模式下没有包上下文，ResourceLoader 读不到 resources.pri，
/// 界面会退化成显示资源键名（如 "Tweak.ShowFileExtensions.Name"），
/// 用户看到的就是"内容不关联实际"。
///
/// 分层策略：ResourceLoader 成功时以 resw 为准（便于本地化），
/// 失败时回退到这里的内置文案（保证任何模式都能正常显示）。
/// 两者一致性由 TweakTextConsistencyTests 锁定。
/// </summary>
public static class TweakTexts
{
    /// <summary>Id → (名称, 说明)。</summary>
    private static readonly Dictionary<string, (string Name, string Summary)> Map =
        new(StringComparer.Ordinal)
        {
            ["Explorer.ShowFileExtensions"] = (
                "显示文件扩展名",
                "避免误改文件类型，也更容易识别可疑文件。"),
            ["Explorer.ShowHiddenFiles"] = (
                "显示隐藏文件",
                "让隐藏的系统文件与配置文件可见。"),
            ["Explorer.OpenToThisPc"] = (
                "打开资源管理器时显示\u201C此电脑\u201D",
                "直接进入磁盘视图，而不是\u201C快速访问\u201D。"),
            ["Explorer.ShowFullPathInTitle"] = (
                "标题栏显示完整路径",
                "窗口标题显示完整路径，而不是仅显示文件夹名。"),
            ["System.ShortcutMenu"] = (
                "完整右键菜单",
                "Windows 11 右键菜单默认折叠，需单击「显示更多选项」才进入完整菜单。此磁贴会向当前用户注册表写入两个 CLSID 启用项，让任意位置右键默认展开完整菜单，无需二次点击；写入前保存原值，可随时还原。写入后如未立即生效，重启资源管理器或重新登录即可。"),
            ["Performance.DisableTaskbarAnimations"] = (
                "关闭任务栏动画",
                "减少动画开销，切换窗口更干脆。"),
            ["Performance.EnableThumbnails"] = (
                "显示缩略图预览",
                "文件夹中显示图片和视频的缩略图，而不是统一图标。"),
            ["Performance.FasterMenuDelay"] = (
                "加快菜单弹出",
                "把菜单展开延迟从默认值调低到 100 毫秒，操作更跟手。"),
            ["Privacy.DisableSuggestedContent"] = (
                "关闭\u201C建议内容\u201D",
                "不再在设置与开始菜单中推送推荐应用。"),
            ["Privacy.DisableSoftLanding"] = (
                "关闭\u201C提示与技巧\u201D",
                "不再弹出首次使用引导与技巧提示。"),
            ["Privacy.DisableSyncProviderNotification"] = (
                "关闭同步提供程序通知",
                "资源管理器中不再提示同步服务。"),
            ["Storage.ConfirmBeforeDelete"] = (
                "删除文件前确认",
                "删除到回收站前弹出确认对话框，降低误删风险。"),
            ["Storage.ShowStatusBar"] = (
                "显示状态栏",
                "资源管理器底部显示选中项目数量与大小。"),
            ["DeepSystem.LimitDiagnosticData"] = (
                "诊断数据限制为\u201C仅必需\u201D",
                "按微软官方策略把诊断数据级别调到最低可用档。不关闭任何安全组件。"),
            ["DeepSystem.DisableWebSearchInStart"] = (
                "关闭开始菜单的联网搜索",
                "搜索框只搜本机内容，不再请求网络结果。"),
        };

    /// <summary>取配置项名称。未登记时返回 Id，便于发现遗漏。</summary>
    public static string Name(string tweakId)
        => Map.TryGetValue(tweakId, out var text) ? text.Name : tweakId;

    /// <summary>取配置项说明。未登记时返回空串。</summary>
    public static string Summary(string tweakId)
        => Map.TryGetValue(tweakId, out var text) ? text.Summary : string.Empty;

    /// <summary>已登记的 Id 集合，供一致性测试使用。</summary>
    public static IReadOnlyCollection<string> RegisteredIds => Map.Keys.ToList();
}
