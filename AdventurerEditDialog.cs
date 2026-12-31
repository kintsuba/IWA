using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using static IWA.LedgerTheme;

namespace IWA;

internal static class AdventurerEditDialog
{
    internal static async Task<int?> ShowLevelAsync(XamlRoot root, InspectorPerson person, bool waiting)
    {
        if (person.Level is not int current || person.LevelLimit is not int limit || limit <= 1) return null;
        var levels = new Slider
        {
            Minimum = 1, Maximum = limit, Value = current, StepFrequency = 1, SmallChange = 1,
            SnapsTo = SliderSnapsTo.StepValues, IsThumbToolTipEnabled = false,
            HorizontalAlignment = HorizontalAlignment.Stretch
        };
        AutomationProperties.SetName(levels, "調節後のレベル");
        AutomationProperties.SetAutomationId(levels, "AdjustedLevel");
        var less = Button("−", ButtonRole.Standard, accessibleName: "レベルを1下げる");
        var more = Button("＋", ButtonRole.Standard, accessibleName: "レベルを1上げる");
        var restore = Button($"Lv. {limit} に戻す", ButtonRole.Standard);
        AutomationProperties.SetAutomationId(less, "DecreaseLevel");
        AutomationProperties.SetAutomationId(more, "IncreaseLevel");
        AutomationProperties.SetAutomationId(restore, "RestoreLevel");
        PadNavigation.Bind(less, () => levels.Value--);
        PadNavigation.Bind(more, () => levels.Value++);
        PadNavigation.Bind(restore, () => levels.Value = limit);
        var row = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
        row.Children.Add(less);
        row.Children.Add(more);
        row.Children.Add(restore);
        var preview = Text("", SectionTitleSize, AccentText);
        AutomationProperties.SetAutomationId(preview, "LevelPreview");
        string destination = waiting ? "カード置場" : "荷物袋";
        var note = Text($"持ちきれないカードは{destination}に移ります。レベルを戻すと、残っているカードを空いた枠に戻します。", BodySize);
        note.TextWrapping = TextWrapping.Wrap;
        var name = Text(person.Name, BodySize);
        name.TextWrapping = TextWrapping.Wrap;
        var dialog = new CenteredActionDialog
        {
            XamlRoot = root, Title = "レベル調節",
            Content = Stack(8, name, preview, levels, row, note),
            PrimaryButtonText = "保存", CloseButtonText = "キャンセル",
            DefaultButton = ContentDialogButton.Primary
        };
        void Update()
        {
            int level = (int)levels.Value;
            preview.Text = $"Lv. {current}  →  Lv. {level}";
            less.IsEnabled = level > 1;
            more.IsEnabled = restore.IsEnabled = level < limit;
            dialog.IsPrimaryButtonEnabled = level != current;
        }
        levels.ValueChanged += (_, _) => Update();
        Update();
        return await dialog.ShowAsync() == ContentDialogResult.Primary ? (int)levels.Value : null;
    }

    internal static async Task<string?> ShowDescriptionAsync(XamlRoot root, string name, string initial)
    {
        var input = new TextBox
        {
            AcceptsReturn = true, TextWrapping = TextWrapping.Wrap, Text = initial,
            MinWidth = Math.Clamp(root.Size.Width - 130, 180, 460),
            Height = Math.Clamp(root.Size.Height * .32, 100, 300)
        };
        StyleEntry(input, BodySize);
        AutomationProperties.SetName(input, "解説");
        AutomationProperties.SetAutomationId(input, "DescriptionText");
        var dialog = new CenteredActionDialog
        {
            XamlRoot = root, Title = Text($"「{name}」の解説を編集", 22, AccentText, role: FontRole.Heading),
            PadActionsFromText = true,
            Content = Stack(6, FieldLabel("解説"), input),
            PrimaryButtonText = "保存", CloseButtonText = "キャンセル",
            DefaultButton = ContentDialogButton.Primary
        };
        dialog.Opened += (_, _) => input.Focus(FocusState.Programmatic);
        return await dialog.ShowAsync() == ContentDialogResult.Primary ? input.Text.ReplaceLineEndings("\n") : null;
    }
}
