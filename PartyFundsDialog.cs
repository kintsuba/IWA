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
        var amount = new TextBox
        {
            Header = "持ち出すパーティ所持金（SP）",
            MinWidth = 195,
            Text = inn.PartyMoney.ToString(CultureInfo.InvariantCulture),
            InputScope = new Microsoft.UI.Xaml.Input.InputScope
            {
                Names = { new Microsoft.UI.Xaml.Input.InputScopeName(Microsoft.UI.Xaml.Input.InputScopeNameValue.Number) }
            }
        };
        AutomationProperties.SetAutomationId(amount, "PartyMoneyInput");
        var range = new TextBlock
        {
            Text = $"{minimum:N0}〜{upper:N0} SP の範囲で指定できます。",
            FontFamily = UiFonts.For(FontRole.Dialog), FontSize = 14, TextWrapping = TextWrapping.Wrap
        };
        var preview = new TextBlock
        {
            FontFamily = UiFonts.For(FontRole.Dialog), FontSize = 16, TextWrapping = TextWrapping.Wrap
        };
        AutomationProperties.SetAutomationId(preview, "PartyMoneyPreview");
        AutomationProperties.SetLiveSetting(preview, AutomationLiveSetting.Polite);
        var content = new StackPanel { Spacing = 12, Children = { amount, range, preview } };
        var dialog = new ContentDialog
        {
            XamlRoot = root, Title = "資金の振り分け", Content = content,
            PrimaryButtonText = "変更する", CloseButtonText = "キャンセル", DefaultButton = ContentDialogButton.Close
        };

        int? ReadAmount() =>
            int.TryParse(amount.Text.Trim().Normalize(NormalizationForm.FormKC),
                NumberStyles.None, CultureInfo.InvariantCulture, out int value) && value >= minimum && value <= upper
                ? value : null;
        void UpdatePreview()
        {
            int? selected = ReadAmount();
            dialog.IsPrimaryButtonEnabled = selected is int value && value != inn.PartyMoney;
            preview.Text = selected is int valid
                ? $"変更後の共有資金：{StatusBar.FormatMoney((int)(total - valid))}"
                : "範囲内の金額を入力してください。";
        }

        amount.TextChanged += (_, _) => UpdatePreview();
        dialog.Opened += (_, _) => { amount.Focus(FocusState.Programmatic); amount.SelectAll(); };
        UpdatePreview();
        return await dialog.ShowAsync() == ContentDialogResult.Primary ? ReadAmount() : null;
    }
}
