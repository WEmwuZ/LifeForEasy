namespace LifeForEasy.Core.Community;

/// <summary>
/// 社区教程骨架的离线预设内容：文本、操作视频占位、效果图占位每类各两条。
/// 全部是中文生活化 Windows 使用技巧的示例草稿，仅用于验证展示骨架；
/// 不联网搜索、不抓取社区内容、不代表已核实或已发布的正式教程。
/// </summary>
public static class CommunityTutorialPresets
{
    /// <summary>所有预设示例共用的标记文本。</summary>
    public const string PresetMarker = "【预设示例 · 骨架】";

    private const string AuthorName = "社区教程预设骨架";

    // 固定时间，保证预设数据与测试完全确定；不代表真实发布日期。
    private static readonly DateTimeOffset PresetUpdatedAt =
        new(2026, 12, 17, 0, 0, 0, TimeSpan.FromHours(8));

    /// <summary>
    /// 生成全部预设示例（文本 2 条、视频 2 条、效果图 2 条）。
    /// 每次调用返回新的只读列表，调用方修改或缓存不会污染其他调用方。
    /// </summary>
    public static IReadOnlyList<CommunityTutorialItem> CreateAll()
    {
        return Array.AsReadOnly<CommunityTutorialItem>(
        [
            Text(
                id: "preset.text.explorer-shortcut",
                title: "预设示例｜用 Win+E 快速打开文件资源管理器",
                summary: "从桌面或任意应用里，用一组键盘快捷键唤出文件资源管理器。",
                body: PresetMarker + "这是一段用于验证文本阅读骨架的示例正文，尚未经过人工核实。\r\n"
                    + "第一步（示例）：同时按下键盘上的 Windows 徽标键和 E 键，观察是否打开了文件资源管理器。\r\n"
                    + "第二步（示例）：在左侧导航栏里找到“此电脑”，把常用文件夹拖到“快速访问”区域，下次就能少点几步。\r\n"
                    + "小提示（示例）：如果你使用的是紧凑键盘或外接键盘，Windows 键的位置可能不同，请以实际键盘标注为准。",
                category: "文件管理"),
            Text(
                id: "preset.text.screen-snip",
                title: "预设示例｜用 Win+Shift+S 截取屏幕的一部分",
                summary: "需要把屏幕上的某块内容发给朋友时，可以先唤起截图工具再框选区域。",
                body: PresetMarker + "这是一段用于验证文本阅读骨架的示例正文，尚未经过人工核实。\r\n"
                    + "第一步（示例）：同时按下 Windows 徽标键、Shift 键和 S 键，屏幕会变暗并出现截图选项。\r\n"
                    + "第二步（示例）：拖动鼠标框选想要保留的区域，截图会进入剪贴板，随后可以粘贴到聊天窗口或画图应用。\r\n"
                    + "小提示（示例）：不同 Windows 版本的截图界面可能略有差异，请以你电脑上的实际显示为准。",
                category: "日常效率"),
            Video(
                id: "preset.video.quick-access",
                title: "预设示例｜把常用文件夹固定到“快速访问”",
                summary: "演示如何把每天都会打开的文件夹放在文件资源管理器左侧，减少来回翻找。",
                body: PresetMarker + "这是一条操作视频占位卡片，用于验证视频卡片的封面占位、时长、标题与说明布局。\r\n"
                    + "完整演示（示例）：打开文件资源管理器 → 右键常用文件夹 → 选择“固定到快速访问” → 重新打开资源管理器确认入口是否出现。\r\n"
                    + "骨架说明：当前没有真实视频文件，点击“展开说明”只切换文字说明；后续接入播放器时，在这个卡片内替换占位区域即可。",
                placeholder: "预设视频占位（骨架）",
                duration: "00:45（预设）",
                coverHint: "封面占位：播放三角 + 文件夹示意图形",
                category: "文件管理"),
            Video(
                id: "preset.video.virtual-desktops",
                title: "预设示例｜用虚拟桌面分开工作与娱乐窗口",
                summary: "演示如何新建、切换和关闭虚拟桌面，让不同的窗口各自待在一张桌面上。",
                body: PresetMarker + "这是一条操作视频占位卡片，用于验证视频卡片的封面占位、时长、标题与说明布局。\r\n"
                    + "完整演示（示例）：按 Win+Tab 打开任务视图 → 选择“新建桌面” → 用 Win+Ctrl+左右方向键在桌面间切换 → 关闭不再需要的桌面。\r\n"
                    + "骨架说明：当前没有真实视频文件，也不联网加载任何视频；这里的时长与步骤均为预设示例，尚未经过人工核实。",
                placeholder: "预设视频占位（骨架）",
                duration: "01:20（预设）",
                coverHint: "封面占位：播放三角 + 多桌面叠放示意图形",
                category: "日常效率"),
            Image(
                id: "preset.image.start-search",
                title: "预设示例｜开始菜单里的常用搜索入口",
                summary: "用色块和几何图形模拟一张开始菜单界面示意图，帮助理解效果图卡片的展示形态。",
                body: PresetMarker + "这是一张程序内生成的占位示意图，不是真实系统截图，也没有附带真实图片文件。\r\n"
                    + "示意图想表达的效果（示例）：打开开始菜单后，在顶部搜索框输入应用名称，即可在结果列表里找到对应应用。\r\n"
                    + "骨架说明：浅蓝色块模拟窗口背景，中央的小卡片模拟搜索区域；后续可以替换为经人工核实、去除个人信息的真实截图。",
                imageAlt: "占位示意图：浅蓝色窗口背景中央有一张搜索卡片，卡片内写着“预设效果图占位（骨架）”。",
                color: "#FFB8D8F4",
                coverHint: "浅蓝色块 + 中央搜索卡片 + 圆点与几何装饰",
                category: "系统设置"),
            Image(
                id: "preset.image.sound-settings",
                title: "预设示例｜系统设置中的声音选项示意",
                summary: "用另一组占位颜色模拟系统设置里的声音设置页，用于检查不同配色下的卡片排版。",
                body: PresetMarker + "这是一张程序内生成的占位示意图，不是真实系统截图，也没有附带真实图片文件。\r\n"
                    + "示意图想表达的效果（示例）：在“设置”的“系统”分类下找到“声音”，调节输出音量并选择播放设备。\r\n"
                    + "骨架说明：浅绿色块模拟设置页面，中央卡片模拟选项区域；具体入口名称以你电脑上的系统实际显示为准。",
                imageAlt: "占位示意图：浅绿色设置页面背景中央有一张选项卡片，卡片内写着“预设效果图占位（骨架）”。",
                color: "#FFC7E8D4",
                coverHint: "浅绿色块 + 中央选项卡片 + 圆形与条形装饰",
                category: "系统设置"),
        ]);
    }

    private static CommunityTutorialItem Text(string id, string title, string summary, string body, string category)
        => new()
        {
            Id = id,
            Title = title,
            Summary = PresetMarker + " " + summary,
            Kind = CommunityTutorialKind.Text,
            Body = body,
            Category = category,
            Author = AuthorName,
            UpdatedAt = PresetUpdatedAt,
        };

    private static CommunityTutorialItem Video(
        string id,
        string title,
        string summary,
        string body,
        string placeholder,
        string duration,
        string coverHint,
        string category)
        => new()
        {
            Id = id,
            Title = title,
            Summary = PresetMarker + " " + summary,
            Kind = CommunityTutorialKind.Video,
            Body = body,
            VideoPlaceholder = placeholder,
            VideoDuration = duration,
            CoverHint = coverHint,
            Category = category,
            Author = AuthorName,
            UpdatedAt = PresetUpdatedAt,
        };

    private static CommunityTutorialItem Image(
        string id,
        string title,
        string summary,
        string body,
        string imageAlt,
        string color,
        string coverHint,
        string category)
        => new()
        {
            Id = id,
            Title = title,
            Summary = PresetMarker + " " + summary,
            Kind = CommunityTutorialKind.ShowcaseImage,
            Body = body,
            ImageAlt = imageAlt,
            PlaceholderColor = color,
            CoverHint = coverHint,
            Category = category,
            Author = AuthorName,
            UpdatedAt = PresetUpdatedAt,
        };
}
