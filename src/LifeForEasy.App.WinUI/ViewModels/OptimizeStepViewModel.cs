using LifeForEasy.App.WinUI.Services;
using LifeForEasy.Core.Setup;
using Microsoft.UI.Xaml;

namespace LifeForEasy.App.WinUI.ViewModels;

/// <summary>优化功能中一个步骤的展示模型。</summary>
public sealed class OptimizeStepViewModel : ObservableObject
{
    private bool _isOobe;
    private bool _isDisabledByOobe;

    public OptimizeStepViewModel(SetupStepGroup group)
    {
        Group = group;
        Options = group.Options
            .Select(o => new TweakOptionViewModel(o.Definition, o.State, o.IsSelectedByDefault))
            .ToList();

        // 磁贴风格按扁平选项列表展示，勾选变化由 OptimizeViewModel 统一汇总。
    }

    /// <summary>底层分组。</summary>
    public SetupStepGroup Group { get; }

    /// <summary>分类 Id。</summary>
    public string CategoryId => Group.Step.CategoryId;

    /// <summary>步骤标题。资源优先，缺失时回退到内置文案。</summary>
    public string Title
        => ResolveText(Group.Step.TitleKey, StepTexts.Title(CategoryId));

    /// <summary>步骤说明。取值策略同 <see cref="Title"/>。</summary>
    public string Description
        => ResolveText(Group.Step.DescriptionKey, StepTexts.Description(CategoryId));

    private static string ResolveText(string resourceKey, string fallback)
    {
        var text = ResourceHelper.Get(resourceKey);
        return string.Equals(text, resourceKey, StringComparison.Ordinal) ? fallback : text;
    }

    /// <summary>是否为深度步骤。</summary>
    public bool IsAdvanced => Group.Step.IsAdvanced;

    /// <summary>该步骤下的配置项。</summary>
    public IReadOnlyList<TweakOptionViewModel> Options { get; }

    /// <summary>该步骤已勾选数量。</summary>
    public int SelectedCount => Options.Count(o => o.IsSelected);

    /// <summary>当前流程是否处于 OOBE。</summary>
    public bool IsOobe
    {
        get => _isOobe;
        set
        {
            if (SetField(ref _isOobe, value))
            {
                OnPropertyChanged(nameof(OobeDisableVisibility));
            }
        }
    }

    /// <summary>OOBE 禁用开关只在 OOBE 中可见。</summary>
    public Visibility OobeDisableVisibility => IsOobe ? Visibility.Visible : Visibility.Collapsed;

    /// <summary>
    /// 是否在 OOBE 中被用户禁用。禁用后该分类的配置项不展示，
    /// 不参与勾选与执行；该状态只在 OOBE 流程中出现。
    /// </summary>
    public bool IsDisabledByOobe
    {
        get => _isDisabledByOobe;
        set
        {
            if (SetField(ref _isDisabledByOobe, value))
            {
                OnPropertyChanged(nameof(IsActive));
                OnPropertyChanged(nameof(DisabledHintVisibility));
                DisabledChanged?.Invoke(this, EventArgs.Empty);
            }
        }
    }

    /// <summary>分类是否参与展示与执行。</summary>
    public bool IsActive => !IsDisabledByOobe;

    /// <summary>禁用一个分类。</summary>
    public bool IsEnabledForOobe
    {
        get => !IsDisabledByOobe;
        set => IsDisabledByOobe = !value;
    }

    /// <summary>OOBE 禁用时显示的提示。</summary>
    public Visibility DisabledHintVisibility
        => IsDisabledByOobe ? Visibility.Visible : Visibility.Collapsed;

    /// <summary>分类禁用状态变化事件。</summary>
    public event EventHandler? DisabledChanged;
}
