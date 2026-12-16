using System.Globalization;
using System.Text;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Automation.Peers;
using Microsoft.UI.Xaml.Controls;
using static IWA.LedgerTheme;

namespace IWA;

internal static class PartyFundsDialog
{
    internal static bool IsAvailable(InnView inn) =>
        inn.MaxMoney is > 0 && !inn.HasCheckpoint && inn.Members.Length > 0;

    internal static async Task<int?> ShowAsync(XamlRoot root, InnView inn)
    {
        if (!IsAvailable(inn) || inn.MaxMoney is not int maximum) return null;
        long total = (long)inn.SharedMoney + inn.PartyMoney;
        long minimum = Math.Max(0, total - maximum);
        long upper = Math.Min(total, maximum);
        var label = Text("持ち出すパーティ所持金（SP）", 16, Ink, role: FontRole.Dialog);
        var amount = new CenteredEntry
        {
            MinWidth = 195,
            Text = inn.PartyMoney.ToString(CultureInfo.InvariantCulture),
            InputScope = new Microsoft.UI.Xaml.Input.InputScope
            {
                Names = { new Microsoft.UI.Xaml.Input.InputScopeName(Microsoft.UI.Xaml.Input.InputScopeNameValue.Number) }
            }
        };
        StyleEntry(amount, 21);
        amount.Background = CaptionPaper;
        amount.Resources["TextControlBackgroundPointerOver"] = PaperHover;
        amount.Resources["TextControlBackgroundFocused"] = CaptionPaper;
        amount.Resources["TextControlForegroundFocused"] = Ink;
        amount.SelectionHighlightColor = Seal;
        AutomationProperties.SetName(amount, "持ち出すパーティ所持金（SP）");
        AutomationProperties.SetAutomationId(amount, "PartyMoneyInput");
        var range = new TextBlock
        {
            Text = $"{minimum:N0}〜{upper:N0} SP の範囲で指定できます。",
            FontFamily = UiFonts.For(FontRole.Dialog), FontSize = 14, Foreground = Muted, TextWrapping = TextWrapping.Wrap
        };
        var preview = new TextBlock
        {
            FontFamily = UiFonts.For(FontRole.Dialog), FontSize = 17, FontWeight = Microsoft.UI.Text.FontWeights.SemiBold, TextWrapping = TextWrapping.Wrap
        };
        AutomationProperties.SetAutomationId(preview, "PartyMoneyPreview");
        AutomationProperties.SetLiveSetting(preview, AutomationLiveSetting.Polite);
        var field = new StackPanel { Spacing = 4, Children = { label, amount } };
        var content = new StackPanel { Spacing = 12, Children = { field, range, preview } };
        var dialog = new LedgerConfirmationDialog
        {
            XamlRoot = root, RequestedTheme = DisplayTheme, Background = FooterPaper, BorderBrush = Edge,
            Title = Text("資金の振り分け", 22, AccentText, role: FontRole.Heading), Content = content,
            PrimaryButtonText = "変更する", CloseButtonText = "キャンセル", DefaultButton = ContentDialogButton.Close
        };

        AutomationProperties.SetName(dialog, "資金の振り分け");
        dialog.Resources["ContentDialogTopOverlay"] = PopupPaper;
        dialog.Resources["ContentDialogSeparatorBorderBrush"] = Edge;
        // WinUI assigns the accent template to the keyboard default (Cancel).
        dialog.Resources["AccentButtonBackgroundPointerOver"] = PaperHover;
        dialog.Resources["AccentButtonBackgroundPressed"] = PaperPressed;
        dialog.Resources["AccentButtonForegroundPointerOver"] = Ink;
        dialog.Resources["AccentButtonForegroundPressed"] = Ink;

        int? ReadAmount() =>
            int.TryParse(amount.Text.Trim().Normalize(NormalizationForm.FormKC),
                NumberStyles.None, CultureInfo.InvariantCulture, out int value) && value >= minimum && value <= upper
                ? value : null;
        void UpdatePreview()
        {
            int? selected = ReadAmount();
            dialog.IsPrimaryButtonEnabled = selected is int value && value != inn.PartyMoney;
            preview.Foreground = selected.HasValue ? AccentText : ErrorText;
            preview.Text = selected is int valid
                ? $"変更後の共有資金：{StatusBar.FormatMoney((int)(total - valid))}"
                : "範囲内の金額を入力してください。";
        }

        amount.TextChanged += (_, _) => UpdatePreview();
        dialog.Opened += (_, _) => { amount.Focus(FocusState.Programmatic); amount.SelectAll(); };
        UpdatePreview();
        return await dialog.ShowAsync() == ContentDialogResult.Primary ? ReadAmount() : null;
    }

    internal sealed class LedgerConfirmationDialog : ContentDialog
    {
        protected override void OnApplyTemplate()
        {
            base.OnApplyTemplate();
            ApplyAction("PrimaryButton", ButtonRole.Primary);
            ApplyAction("CloseButton", ButtonRole.Standard);
        }

        private void ApplyAction(string part, ButtonRole role)
        {
            if (GetTemplateChild(part) is not Button button) return;
            StyleButton(button, role);
            button.MinHeight = ButtonHeight(ButtonRole.Primary);
            button.FontFamily = UiFonts.For(FontRole.Button);
            button.BorderThickness = new Thickness(1);
            button.CornerRadius = new CornerRadius(2);
        }
    }
}
