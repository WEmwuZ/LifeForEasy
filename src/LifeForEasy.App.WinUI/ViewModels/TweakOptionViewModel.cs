using LifeForEasy.App.WinUI.Services;
using LifeForEasy.Core.Tweaks;

namespace LifeForEasy.App.WinUI.ViewModels;

/// <summary>单个配置项的展示模型。</summary>
public sealed class TweakOptionViewModel : ObservableObject
{
    private bool _isSelected;

    public TweakOptionViewModel(TweakDefinition definition, TweakState state, bool isSelected)
    {
        Definition = definition;
        State = state;
        _isSelected = isSelected;
    }

    /// <summary>配置项定义。</summary>
    public TweakDefinition Definition { get; }

    /// <summary>当前状态。应用或回滚后会被刷新。</summary>
    public TweakState State { get; private set; }

    /// <summary>更新检测状态并通知界面刷新所有派生属性。</summary>
    public void UpdateState(TweakState state)
    {
        State = state;
        OnPropertyChanged(nameof(State));
        OnPropertyChanged(nameof(ChangeText));
        OnPropertyChanged(nameof(IsApplied));
    }

    /// <summary>配置项 Id。</summary>
    public string Id => Definition.Id;

    /// <summary>
    /// 显示名称。优先读 resw 资源（便于本地化），
    /// 资源不可用时回退到内置文案，避免界面显示成资源键名。
    /// </summary>
    public string Name
        => ResolveText(Definition.DisplayNameKey, TweakTexts.Name(Id));

    /// <summary>说明文本。取值策略同 <see cref="Name"/>。</summary>
    public string Summary
        => ResolveText(Definition.SummaryKey, TweakTexts.Summary(Id));

    /// <summary>
    /// 磁贴短标题：取显示名称的前 4-6 个中文字符，超长截断并加省略号。
    /// </summary>
    public string ShortTitle
    {
        get
        {
            var name = Name;
            return name.Length <= 6 ? name : name[..6] + "…";
        }
    }

    /// <summary>所属分类标签（如「外观与交互」）。</summary>
    public string CategoryLabel => StepTexts.Title(Definition.CategoryId);

    /// <summary>
    /// 磁贴右侧的归类小标签。一个小标签对应一个大标签（分类），
    /// 用短词标明该磁贴与什么相关：外观 / 性能 / 隐私 / 存储 / 系统。
    /// </summary>
    public string CategoryTagText => Definition.CategoryId switch
    {
        "Appearance" => "外观",
        "Performance" => "性能",
        "Privacy" => "隐私",
        "Storage" => "存储",
        "DeepSystem" => "系统",
        _ => "其他",
    };

    /// <summary>
    /// 预览图占位色。项目暂无逐项图片资源，先按分类给出等尺寸的彩色占位图，
    /// 上传实际图片后把覆盖层里的 Border 换成 Image 绑定即可。
    /// </summary>
    public string PreviewPlaceholderHex => Definition.CategoryId switch
    {
        "Appearance" => "#FF2B6CB0",
        "Performance" => "#FF2F855A",
        "Privacy" => "#FF6B46C1",
        "Storage" => "#FFB7791F",
        "DeepSystem" => "#FFC53030",
        _ => "#FF4A5568",
    };

    /// <summary>预览图上的分类图示（占位图内容）。</summary>
    public string PreviewEmoji => Definition.CategoryId switch
    {
        "Appearance" => "🎨",
        "Performance" => "⚡",
        "Privacy" => "🔒",
        "Storage" => "💾",
        "DeepSystem" => "🔧",
        _ => "✨",
    };

    /// <summary>
    /// 预览图高清资源路径（512×512 彩色占位原图，后续替换为实际图片）。
    /// 悬停预览时用原图等比缩放显示，不做低分辨率放大。
    /// </summary>
    public string PreviewImageUri => Definition.CategoryId switch
    {
        "Appearance" => "ms-appx:///Assets/Preview/Appearance.png",
        "Performance" => "ms-appx:///Assets/Preview/Performance.png",
        "Privacy" => "ms-appx:///Assets/Preview/Privacy.png",
        "Storage" => "ms-appx:///Assets/Preview/Storage.png",
        "DeepSystem" => "ms-appx:///Assets/Preview/DeepSystem.png",
        _ => "ms-appx:///Assets/Preview/Default.png",
    };

    /// <summary>风险标签文本（安全 / 进阶 / 深度），用于详情页标签展示。</summary>
    public string RiskLabel => Definition.Risk switch
    {
        RiskLevel.Safe => "安全",
        RiskLevel.Advanced => "进阶",
        RiskLevel.Deep => "深度",
        _ => string.Empty,
    };

    /// <summary>是否为深度项，用于详情页标签展示。</summary>
    public bool IsDeep => Definition.Risk == RiskLevel.Deep;

    /// <summary>
    /// 详细信息：实际操作内容。把注册表目标值转成可读描述。
    /// </summary>
    public string OperationText
    {
        get
        {
            var target = State.TargetValueText ?? Definition.Binding?.TargetDisplayText ?? "目标值";
            return $"将设置「{target}」写入系统。应用前会先保存当前值到快照，随时可以一键还原。";
        }
    }

    /// <summary>详细信息：效果是什么。</summary>
    public string EffectText => Summary;

    /// <summary>
    /// 资源优先、内置文案兜底的取值逻辑。
    /// ResourceLoader 返回键名本身说明没加载到，此时用内置文案。
    /// </summary>
    private static string ResolveText(string resourceKey, string fallback)
    {
        var text = ResourceHelper.Get(resourceKey);

        // Get 在缺失时返回键名本身，据此判断是否需要兜底。
        return string.Equals(text, resourceKey, StringComparison.Ordinal)
            ? fallback
            : text;
    }

    /// <summary>"当前值 → 目标值"文本。</summary>
    public string ChangeText
    {
        get
        {
            var current = State.CurrentValueText ?? "—";
            var target = State.TargetValueText ?? "—";
            return $"{current} → {target}";
        }
    }

    /// <summary>是否已应用。</summary>
    public bool IsApplied => State.IsApplied;

    /// <summary>是否勾选。</summary>
    public bool IsSelected
    {
        get => _isSelected;
        set
        {
            if (SetField(ref _isSelected, value))
            {
                SelectionChanged?.Invoke(this, EventArgs.Empty);
            }
        }
    }

    /// <summary>勾选状态变化事件。</summary>
    public event EventHandler? SelectionChanged;
}
