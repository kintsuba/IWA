using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using static IWA.LedgerTheme;

namespace IWA;

internal static class StatusBar
{
    internal static Border ForInn(InnView inn, bool camping, Action<bool> changeMode, Func<Task> showSettings)
    {
        bool hasParty = inn.Members.Length > 0;
        var camp = ModeButton("キャンプ");
        camp.IsEnabled = hasParty;
        var table = ModeButton("テーブル");
        AutomationProperties.SetAutomationId(camp, "InnCamp");
        AutomationProperties.SetAutomationId(table, "InnTable");
        bool selectedCamp = camping;
        void Select(bool showCamp)
        {
            camp.IsChecked = showCamp;
            table.IsChecked = !showCamp;
        }
        Select(camping);
        void ChangeMode(bool showCamp)
        {
            if (selectedCamp == showCamp) return;
            selectedCamp = showCamp;
            Select(showCamp);
            changeMode(showCamp);
        }
        camp.Checked += (_, _) => ChangeMode(true);
        table.Checked += (_, _) => ChangeMode(false);
        camp.Unchecked += (_, _) => { if (selectedCamp) camp.IsChecked = true; };
        table.Unchecked += (_, _) => { if (!selectedCamp) table.IsChecked = true; };

        var modes = new StackPanel { Spacing = 4, Orientation = Orientation.Horizontal };
        modes.Children.Add(camp);
        modes.Children.Add(table);
        return Create(modes, InnBalances(inn), SettingsButton(showSettings));
    }

    internal static Button SettingsButton(Func<Task> showSettings)
    {
        var settings = IconButton(Symbol.Setting, "設定");
        settings.Click += async (_, _) => await showSettings();
        return settings;
    }

    internal static StackPanel InnBalances(InnView inn) => Balances(inn.SharedMoney, "InnSharedMoney",
        inn.Members.Length > 0 ? BalanceValue("InnPartyMoney", FormatMoney(inn.PartyMoney)) : null);

    internal static StackPanel Balances(int sharedMoney, string sharedId, TextBlock? partyMoney)
    {
        var balances = new StackPanel { Orientation = Orientation.Horizontal };
        balances.Children.Add(Balance("共有資金", BalanceValue(sharedId, FormatMoney(sharedMoney)), 0x2C372F));
        if (partyMoney is not null)
        {
            var purse = Balance("パーティ所持金", partyMoney, 0x2E3042);
            void UpdatePurse() => purse.Visibility = partyMoney.Text.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
            UpdatePurse();
            partyMoney.RegisterPropertyChangedCallback(TextBlock.TextProperty, (_, _) => UpdatePurse());
            purse.Margin = new Thickness(8, 0, 0, 0);
            balances.Children.Add(purse);
        }
        return balances;
    }

    internal static Border Create(FrameworkElement? left, FrameworkElement? balances, FrameworkElement right)
    {
        const double gap = 10;
        var row = new Grid { ColumnSpacing = gap, Padding = new Thickness(12, 6, 12, 6) };
        // Equal side columns keep the balances centered even when the side controls differ in width.
        row.ColumnDefinitions.Add(new ColumnDefinition());
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        row.ColumnDefinitions.Add(new ColumnDefinition());
        row.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        row.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        if (left is not null)
        {
            left.HorizontalAlignment = HorizontalAlignment.Left;
            left.VerticalAlignment = VerticalAlignment.Center;
            row.Children.Add(left);
        }
        if (balances is not null)
        {
            balances.HorizontalAlignment = HorizontalAlignment.Center;
            balances.VerticalAlignment = VerticalAlignment.Center;
            row.Children.Add(balances);
            Grid.SetColumn(balances, 1);
        }
        right.HorizontalAlignment = HorizontalAlignment.Right;
        right.VerticalAlignment = VerticalAlignment.Center;
        row.Children.Add(right);
        Grid.SetColumn(right, 2);

        void Arrange(double width)
        {
            if (balances is null) return;
            var unconstrained = new Windows.Foundation.Size(double.PositiveInfinity, double.PositiveInfinity);
            left?.Measure(unconstrained);
            balances.Measure(unconstrained);
            right.Measure(unconstrained);
            double sideWidth = Math.Max(left?.DesiredSize.Width ?? 0, right.DesiredSize.Width);
            double minimum = row.Padding.Left + row.Padding.Right + 2 * (sideWidth + gap) + balances.DesiredSize.Width;
            bool narrow = width < Math.Ceiling(minimum);

            if (left is not null) Grid.SetColumnSpan(left, narrow ? 3 : 1);
            Grid.SetColumn(balances, narrow ? 0 : 1);
            Grid.SetColumnSpan(balances, narrow ? 3 : 1);
            Grid.SetRow(balances, narrow ? 1 : 0);
            Grid.SetColumn(right, narrow ? 0 : 2);
            Grid.SetColumnSpan(right, narrow ? 3 : 1);
            row.RowSpacing = narrow ? 6 : 0;
        }
        row.SizeChanged += (_, args) => Arrange(args.NewSize.Width);
        if (balances is not null)
            balances.SizeChanged += (_, args) =>
            {
                if (args.NewSize.Width != args.PreviousSize.Width) Arrange(row.ActualWidth);
            };
        if (left is not null)
            left.SizeChanged += (_, args) =>
            {
                if (args.NewSize.Width != args.PreviousSize.Width) Arrange(row.ActualWidth);
            };

        var bar = new Border
        {
            Child = row, Background = StatusBackground,
            BorderBrush = Edge, BorderThickness = new Thickness(0, 1, 0, 0)
        };
        AutomationProperties.SetAutomationId(bar, "StatusBar");
        return bar;
    }

    internal static ToggleButton ModeButton(string label)
    {
        var button = new ToggleButton
        {
            Content = label, FontFamily = UiFonts.For(FontRole.Tab), FontSize = UiFonts.Size(FontRole.Tab, 17),
            MinHeight = 38, Padding = new Thickness(12, 6, 12, 4), CornerRadius = new CornerRadius(2),
            Background = Brush(0x423139), Foreground = Ivory,
            BorderBrush = Edge, BorderThickness = new Thickness(1),
        };
        button.Resources["ToggleButtonBackgroundPointerOver"] = Brush(0x584047);
        button.Resources["ToggleButtonForegroundPointerOver"] = Ivory;
        button.Resources["ToggleButtonBackgroundChecked"] = Selection;
        button.Resources["ToggleButtonBackgroundCheckedPointerOver"] = SelectionHover;
        button.Resources["ToggleButtonForegroundChecked"] = Ink;
        button.Resources["ToggleButtonForegroundCheckedPointerOver"] = Ink;
        return button;
    }

    internal static string FormatMoney(int amount) => $"{amount:N0} SP";

    internal static TextBlock BalanceValue(string id, string text = "")
    {
        var value = Text(text, 17, Ivory, role: FontRole.Status);
        value.TextWrapping = TextWrapping.NoWrap;
        AutomationProperties.SetAutomationId(value, id);
        return value;
    }

    private static Border Balance(string label, TextBlock value, uint background)
    {
        var content = new StackPanel();
        content.Children.Add(Text(label, 13, Brush(0xE5D2B5), role: FontRole.Status));
        content.Children.Add(value);
        var badge = new Border
        {
            MinWidth = 100, Child = content,
            Background = Brush(background), BorderBrush = Edge, BorderThickness = new Thickness(1),
            Padding = new Thickness(9, 3, 9, 3), CornerRadius = new CornerRadius(2)
        };
        return badge;
    }
}
