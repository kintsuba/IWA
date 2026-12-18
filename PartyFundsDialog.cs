using System.Globalization;
using System.Text;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Automation.Peers;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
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
        var slider = new Slider
        {
            Maximum = upper, Minimum = minimum, Value = inn.PartyMoney,
            StepFrequency = 1, SmallChange = 1,
            LargeChange = Math.Max(1, Math.Round((upper - minimum) / 20d)),
            SnapsTo = SliderSnapsTo.StepValues,
            IsThumbToolTipEnabled = false,
            UseSystemFocusVisuals = false,
            IsEnabled = upper > minimum,
            HorizontalAlignment = HorizontalAlignment.Stretch
        };
        AutomationProperties.SetName(slider, "持ち出すパーティ所持金を調整（SP）");
        AutomationProperties.SetAutomationId(slider, "PartyMoneySlider");
        var sliderAccent = DisplayTheme == ElementTheme.Dark ? AccentText : Seal;
        slider.Resources["SliderTrackValueFill"] = sliderAccent;
        slider.Resources["SliderTrackValueFillPointerOver"] = ActionHover;
        slider.Resources["SliderTrackValueFillPressed"] = ActionPressed;
        slider.Resources["SliderThumbBackground"] = sliderAccent;
        slider.Resources["SliderThumbBackgroundPointerOver"] = ActionHover;
        slider.Resources["SliderThumbBackgroundPressed"] = ActionPressed;
        slider.Resources["SliderTrackFill"] = Edge;
        slider.Resources["SliderTrackFillPointerOver"] = Edge;
        slider.Resources["SliderTrackFillPressed"] = Edge;
        var range = new Grid
        {
            ColumnSpacing = 12,
            ColumnDefinitions = { new ColumnDefinition(), new ColumnDefinition() }
        };
        var low = Text($"{minimum:N0} SP", NoteSize, Muted, role: FontRole.Dialog);
        var high = Text($"{upper:N0} SP", NoteSize, Muted, role: FontRole.Dialog);
        high.TextAlignment = TextAlignment.Right;
        Grid.SetColumn(high, 1);
        range.Children.Add(low);
        range.Children.Add(high);
        var adjustment = new StackPanel();
        if (slider.IsEnabled)
        {
            adjustment.Children.Add(slider);
            adjustment.Children.Add(range);
        }
        else
        {
            amount.IsReadOnly = true;
            adjustment.Children.Add(Text("この残高では資金を振り分けられません。", NoteSize, Muted, role: FontRole.Dialog));
        }
        var preview = new TextBlock
        {
            FontFamily = UiFonts.For(FontRole.Dialog), FontSize = 17, FontWeight = Microsoft.UI.Text.FontWeights.SemiBold, TextWrapping = TextWrapping.Wrap
        };
        AutomationProperties.SetAutomationId(preview, "PartyMoneyPreview");
        AutomationProperties.SetLiveSetting(preview, AutomationLiveSetting.Polite);
        var field = new StackPanel { Spacing = 4, Children = { label, amount } };
        var content = new StackPanel { Spacing = 12, Children = { field, adjustment, preview } };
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

        bool syncing = false;
        amount.TextChanged += (_, _) =>
        {
            if (syncing) return;
            if (ReadAmount() is int value && slider.Value != value)
            {
                syncing = true;
                slider.Value = value;
                syncing = false;
            }
            UpdatePreview();
        };
        slider.ValueChanged += (_, _) =>
        {
            if (syncing) return;
            syncing = true;
            amount.Text = ((int)slider.Value).ToString(CultureInfo.InvariantCulture);
            syncing = false;
            UpdatePreview();
        };
        dialog.Opened += (_, _) =>
        {
            if (!amount.IsReadOnly)
            {
                amount.Focus(FocusState.Programmatic);
                amount.SelectAll();
            }
        };
        UpdatePreview();
        return await dialog.ShowAsync() == ContentDialogResult.Primary ? ReadAmount() : null;
    }

    internal sealed class LedgerConfirmationDialog : ContentDialog
    {
        protected override void OnApplyTemplate()
        {
            base.OnApplyTemplate();
            ApplyAction("PrimaryButton", ButtonRole.Primary);
            ApplyAction("SecondaryButton", ButtonRole.Standard);
            ApplyAction("CloseButton", ButtonRole.Standard);
            if (string.IsNullOrEmpty(PrimaryButtonText) && string.IsNullOrEmpty(SecondaryButtonText) &&
                GetTemplateChild("CloseButton") is Button { Parent: Grid actions } close)
            {
                Grid.SetColumn(close, 0);
                Grid.SetColumnSpan(close, Math.Max(1, actions.ColumnDefinitions.Count));
                close.HorizontalAlignment = HorizontalAlignment.Center;
                close.MinWidth = 160;
            }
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
