using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using static IWA.LedgerTheme;

namespace IWA;

internal static class AdventurerEditDialog
{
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
