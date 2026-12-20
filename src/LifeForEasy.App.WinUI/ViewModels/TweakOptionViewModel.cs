using LifeForEasy.App.WinUI.Services;
using LifeForEasy.Core.Tweaks;

namespace LifeForEasy.App.WinUI.ViewModels;

/// <summary>单个配置项的展示模型。</summary>
public sealed class TweakOptionViewModel : ObservableObject
{
    private bool _isFavorite;
    private bool _isHidden;

    public TweakOptionViewModel(TweakDefinition definition, TweakState state)
    {
        Definition = definition;
        State = state;

        // 收藏与隐藏是用户偏好，重建计划时按持久化列表恢复。
        var preferences = AppServices.Current.Preferences;
        _isFavorite = preferences.FavoriteTweaks.Contains(definition.Id, StringComparer.Ordinal);
        _isHidden = preferences.HiddenTweaks.Contains(definition.Id, StringComparer.Ordinal);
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
        OnPropertyChanged(nameof(OperationText));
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

    /// <summary>是否为完整右键菜单磁贴（详情文案说明两条注册表值的写入）。</summary>
    public bool IsSystemMenuTile => IsSystemMenuTweak(Definition);

    /// <summary>是否为一次性触发型委托项：无注册表绑定、无需管理员权限。</summary>
    public bool IsInstantAction => IsInstantTweak(Definition);

    /// <summary>根据定义判断是否为完整右键菜单磁贴。</summary>
    public static bool IsSystemMenuTweak(TweakDefinition definition)
    {
        ArgumentNullException.ThrowIfNull(definition);
        return string.Equals(definition.Id, Core.Tweaks.BuiltIn.SystemMenuTweak.Id, StringComparison.Ordinal);
    }

    /// <summary>
    /// 根据定义判断是否为非提权委托式项：Binding 为空且不需要管理员权限。
    /// 这类项直接用户态执行、不弹 UAC，确认弹窗与预览文案也不应声称需要管理员权限。
    /// </summary>
    public static bool IsInstantTweak(TweakDefinition definition)
    {
        ArgumentNullException.ThrowIfNull(definition);
        return definition.Binding is null && !definition.RequiresElevation;
    }

    /// <summary>
    /// 详细信息：执行内容。把注册表目标值转成可读描述。
    /// 完整右键菜单磁贴写入两条注册表值；一次性委托项没有注册表写入，改为说明触发行为。
    /// </summary>
    public string OperationText
    {
        get
        {
            if (IsSystemMenuTile)
            {
                return "在当前用户注册表的 Classes\\CLSID 下写入两个 InprocServer32 的(默认)值（均为空字符串），启用 Windows 经典完整右键菜单。应用前会先保存这两个值的原始值到快照，随时可以一键还原。";
            }

            if (Definition.Binding is null)
            {
                var target = State.TargetValueText ?? "执行操作";
                return $"立即执行「{target}」。该项为一次性操作，不写入系统设置，无需管理员权限，也不会生成可还原的快照。";
            }

            var bindingTarget = State.TargetValueText ?? Definition.Binding.TargetDisplayText ?? "目标值";
            if (Definition.AdditionalBindings.Count > 0)
            {
                return $"将 {Definition.AllBindings.Count} 个注册表值设置为「{bindingTarget}」并写入系统。应用前会先保存全部原始值到快照，随时可以一键还原。";
            }

            return $"将设置「{bindingTarget}」写入系统。应用前会先保存当前值到快照，随时可以一键还原。";
        }
    }

    /// <summary>详细信息：效果。</summary>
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

    /// <summary>是否被用户收藏（磁贴显示星标并排在前面）。</summary>
    public bool IsFavorite
    {
        get => _isFavorite;
        set
        {
            SetField(ref _isFavorite, value);
        }
    }

    /// <summary>是否被用户隐藏（不在优化功能页显示，可在设置中重新开启）。</summary>
    public bool IsHidden
    {
        get => _isHidden;
        set => SetField(ref _isHidden, value);
    }
}
