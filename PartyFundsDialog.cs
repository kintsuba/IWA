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
    internal sealed record Change(int Money, int? SharedMoney = null, long ModeVersion = 0)
    {
        internal bool IsDirect => SharedMoney.HasValue;
        internal bool IsCurrent => !IsDirect || NumericDisplay.UtilityEnabled && NumericDisplay.ModeVersion == ModeVersion;
    }

    internal static bool CanRedistribute(InnView inn) =>
        inn.MaxMoney is > 0 && !inn.HasCheckpoint && inn.Members.Length > 0;

    internal static bool CanDirectEdit(InnView inn) =>
        NumericDisplay.UtilityEnabled && inn.SupportsUtilityRecords && inn.MaxMoney is > 0 && !inn.HasCheckpoint;

    internal static bool IsAvailable(InnView inn) => CanRedistribute(inn) || CanDirectEdit(inn);

    internal static async Task<Change?> ShowAsync(XamlRoot root, InnView inn)
    {
        if (!CanRedistribute(inn))
            return CanDirectEdit(inn) ? await ShowDirectAsync(root, inn, NumericDisplay.ModeVersion) : null;
        if (inn.MaxMoney is not int maximum) return null;
        long modeVersion = NumericDisplay.ModeVersion;
        bool allowDirect = CanDirectEdit(inn);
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
        double amountWidth=FormSizing.Entry(amount,upper.ToString(CultureInfo.InvariantCulture),shortValue:true);
        amount.Width=amountWidth;amount.HorizontalAlignment=HorizontalAlignment.Left;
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
        var dialog = new CenteredActionDialog
        {
            XamlRoot = root, RequestedTheme = DisplayTheme, Background = FooterPaper, BorderBrush = Edge,
            Title = Text("資金の振り分け", 22, AccentText, role: FontRole.Heading), Content = content,
            PrimaryButtonText = "変更する", SecondaryButtonText = allowDirect ? "総額変更" : "",
            CloseButtonText = "キャンセル", DefaultButton = ContentDialogButton.Close
        };

        AutomationProperties.SetName(dialog, "資金の振り分け");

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
        var result = await dialog.ShowAsync();
        if (result == ContentDialogResult.Secondary && allowDirect && modeVersion == NumericDisplay.ModeVersion && CanDirectEdit(inn))
            return await ShowDirectAsync(root, inn, modeVersion);
        return result == ContentDialogResult.Primary && ReadAmount() is int value ? new Change(value) : null;
    }

    private static async Task<Change?> ShowDirectAsync(XamlRoot root, InnView inn, long modeVersion)
    {
        if (!CanDirectEdit(inn) || NumericDisplay.ModeVersion != modeVersion || inn.MaxMoney is not int maximum) return null;
        var notes = Text("ユーティリティモードで残高を直接変更します。資金の合計は維持されません。", 16, Muted, role: FontRole.Dialog);
        notes.TextWrapping = TextWrapping.Wrap;
        CenteredEntry Amount(string name, string id, int value)
        {
            var entry = new CenteredEntry
            {
                Text = value.ToString(CultureInfo.InvariantCulture),
                InputScope = new Microsoft.UI.Xaml.Input.InputScope
                {
                    Names = { new Microsoft.UI.Xaml.Input.InputScopeName(Microsoft.UI.Xaml.Input.InputScopeNameValue.Number) }
                }
            };
            StyleEntry(entry, 21);
            entry.Width = FormSizing.Entry(entry, maximum.ToString(CultureInfo.InvariantCulture), shortValue: true);
            entry.HorizontalAlignment = HorizontalAlignment.Left;
            AutomationProperties.SetName(entry, name + "（SP）");
            AutomationProperties.SetAutomationId(entry, id);
            return entry;
        }
        var shared = Amount("共有資金", "UtilitySharedMoneyInput", inn.SharedMoney);
        bool hasParty = inn.Members.Length > 0;
        var money = Amount("パーティ所持金", "UtilityPartyMoneyInput", inn.PartyMoney);
        var content = new StackPanel { Spacing = 8, Children = { notes,
            Text("共有資金（SP）", 16, Ink, role: FontRole.Dialog), shared } };
        if (hasParty)
        {
            content.Children.Add(Text("パーティ所持金（SP）", 16, Ink, role: FontRole.Dialog));
            content.Children.Add(money);
        }
        else
        {
            var emptyParty = Text("パーティがいないため共有資金だけを変更できます。", 15, Muted, role: FontRole.Dialog);
            emptyParty.TextWrapping = TextWrapping.Wrap;
            content.Children.Add(emptyParty);
        }
        var preview = Text("", 16, AccentText, role: FontRole.Dialog);
        preview.TextWrapping = TextWrapping.Wrap;
        AutomationProperties.SetLiveSetting(preview, AutomationLiveSetting.Polite);
        AutomationProperties.SetAutomationId(preview, "UtilityFundsPreview");
        content.Children.Add(preview);
        var dialog = new CenteredActionDialog
        {
            XamlRoot = root, Title = "資金の変更", Content = new ScrollViewer
            {
                Content = content, HorizontalScrollMode = ScrollMode.Disabled,
                VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
                MaxHeight = Math.Max(120, root.Size.Height - 200)
            },
            PrimaryButtonText = "変更する", CloseButtonText = "キャンセル", DefaultButton = ContentDialogButton.Close
        };
        AutomationProperties.SetName(dialog, "資金の変更");
        int? Read(CenteredEntry entry) =>
            int.TryParse(entry.Text.Trim().Normalize(NormalizationForm.FormKC), NumberStyles.None,
                CultureInfo.InvariantCulture, out int value) && value >= 0 && value <= maximum ? value : null;
        Change? ReadChange()
        {
            if (!CanDirectEdit(inn) || NumericDisplay.ModeVersion != modeVersion ||
                Read(shared) is not int a || (hasParty ? Read(money) : 0) is not int b) return null;
            return new Change(b, a, modeVersion);
        }
        void Update()
        {
            var change = ReadChange();
            dialog.IsPrimaryButtonEnabled = change is not null &&
                (change.Money != inn.PartyMoney || change.SharedMoney != inn.SharedMoney);
            preview.Foreground = change is null ? ErrorText : AccentText;
            preview.Text = change is null
                ? $"0～{maximum:N0} SPの金額を入力してください。"
                : $"共有資金：{StatusBar.FormatMoney(inn.SharedMoney)} → {StatusBar.FormatMoney(change.SharedMoney!.Value)}"
                    + (hasParty ? $"\nパーティ所持金：{StatusBar.FormatMoney(inn.PartyMoney)} → {StatusBar.FormatMoney(change.Money)}" : "");
        }
        shared.TextChanged += (_, _) => Update();
        money.TextChanged += (_, _) => Update();
        dialog.Opened += (_, _) => { shared.Focus(FocusState.Programmatic); shared.SelectAll(); };
        void ModeChanged()
        {
            Update();
            if (!CanDirectEdit(inn) || NumericDisplay.ModeVersion != modeVersion) dialog.Hide();
        }
        NumericDisplay.OperationModeChanged += ModeChanged;
        try
        {
            Update();
            return await dialog.ShowAsync() == ContentDialogResult.Primary ? ReadChange() : null;
        }
        finally { NumericDisplay.OperationModeChanged -= ModeChanged; }
    }
}
