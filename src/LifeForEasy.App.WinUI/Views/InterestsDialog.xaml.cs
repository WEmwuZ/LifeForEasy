using LifeForEasy.App.WinUI.Services;
using LifeForEasy.Core.Setup;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;

namespace LifeForEasy.App.WinUI.Views;

/// <summary>
/// 首次启动的「感兴趣的内容」弹窗。
/// 以可多选的标签按钮展示安全分类（深度系统项由进阶开关单独控制）。
/// </summary>
public sealed partial class InterestsDialog : ContentDialog
{
    private const int ColumnCount = 2;
    private readonly Dictionary<string, ToggleButton> _tags = new(StringComparer.Ordinal);

    public InterestsDialog()
    {
        InitializeComponent();
        Win11DialogChrome.ApplyOnLoaded(this);
        BuildTags();
    }

    /// <summary>用户勾选的分类 Id，按标签构建顺序排列。</summary>
    public IReadOnlyList<string> SelectedCategories
        => _tags.Where(kv => kv.Value.IsChecked == true).Select(kv => kv.Key).ToList();

    private void BuildTags()
    {
        var categories = SetupSteps.All
            .Where(s => !s.IsAdvanced)
            .OrderBy(s => s.Order)
            .ToList();

        for (var i = 0; i < categories.Count; i++)
        {
            var step = categories[i];
            var tag = new ToggleButton
            {
                Content = $"{EmojiFor(step.CategoryId)} {ResolveTitle(step)}",
                IsChecked = true,
                HorizontalAlignment = HorizontalAlignment.Stretch,
                HorizontalContentAlignment = HorizontalAlignment.Left,
                MinHeight = 40,
                Padding = new Thickness(14, 8, 14, 8),
                CornerRadius = new CornerRadius(18),
            };

            Grid.SetRow(tag, i / ColumnCount);
            Grid.SetColumn(tag, i % ColumnCount);
            TagsHost.Children.Add(tag);
            _tags[step.CategoryId] = tag;
        }

        var rows = (categories.Count + ColumnCount - 1) / ColumnCount;
        for (var r = 0; r < rows; r++)
        {
            TagsHost.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        }

        for (var c = 0; c < ColumnCount; c++)
        {
            TagsHost.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        }
    }

    private static string ResolveTitle(SetupStep step)
    {
        var text = ResourceHelper.Get(step.TitleKey);
        return string.Equals(text, step.TitleKey, StringComparison.Ordinal)
            ? StepTexts.Title(step.CategoryId)
            : text;
    }

    private static string EmojiFor(string categoryId) => categoryId switch
    {
        "Appearance" => "🎨",
        "Performance" => "⚡",
        "Privacy" => "🔒",
        "Storage" => "💾",
        _ => "✨",
    };
}
