using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Windows.Foundation;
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

    internal static StackPanel AdventureActions(Button leave, Button menu, Button settings)
    {
        leave.Margin = new Thickness(0, 0, 4, 0);
        return new StackPanel { Orientation = Orientation.Horizontal, Spacing = 4,
            Children = { leave, menu, settings } };
    }

    internal static StackPanel InnBalances(InnView inn) => Balances(inn.SharedMoney, "InnSharedMoney",
        inn.Members.Length > 0 ? BalanceValue("InnPartyMoney", FormatMoney(inn.PartyMoney)) : null);

    internal static StackPanel Balances(int sharedMoney, string sharedId, TextBlock? partyMoney) =>
        Balances(sharedMoney, sharedId, partyMoney, out _);

    internal static StackPanel Balances(int sharedMoney, string sharedId, TextBlock? partyMoney, out Border sharedBalance)
    {
        var balances = new StackPanel { Orientation = Orientation.Horizontal };
        var shared = Balance("共有資金", BalanceValue(sharedId, FormatMoney(sharedMoney)), 0x2C372F);
        sharedBalance = shared;
        balances.Children.Add(shared);
        if (partyMoney is not null)
        {
            var purse = Balance("パーティ所持金", partyMoney, 0x2E3042);
            void UpdatePurse() => purse.Visibility = partyMoney.Text.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
            UpdatePurse();
            partyMoney.RegisterPropertyChangedCallback(TextBlock.TextProperty, (_, _) => UpdatePurse());
            void UpdateSpacing() => purse.Margin = new Thickness(
                shared.Visibility == Visibility.Visible ? 8 : 0, 0, 0, 0);
            UpdateSpacing();
            shared.RegisterPropertyChangedCallback(UIElement.VisibilityProperty, (_, _) => UpdateSpacing());
            balances.Children.Add(purse);
        }
        return balances;
    }

    internal static Border Create(FrameworkElement? left, FrameworkElement? balances, FrameworkElement right)
    {
        var bar = new Border
        {
            Child = new BarLayout(left, balances, right), Background = StatusBackground,
            BorderBrush = Edge, BorderThickness = new Thickness(0, 1, 0, 0)
        };
        AutomationProperties.SetAutomationId(bar, "StatusBar");
        return bar;
    }

    private sealed class BarLayout : Grid
    {
        private readonly FrameworkElement? _left;
        private readonly FrameworkElement? _balances;
        private readonly FrameworkElement _right;
        private readonly double _minimumSingleRowWidth;
        private readonly double _controlsHeight;
        private readonly double _fundsHeight;
        private bool? _twoRows;

        internal BarLayout(FrameworkElement? left, FrameworkElement? balances, FrameworkElement right)
        {
            _left = left;
            _balances = balances;
            _right = right;
            ColumnSpacing = 10;
            Padding = new Thickness(12, 6, 12, 6);
            // Equal side columns keep the balances centered.
            ColumnDefinitions.Add(new ColumnDefinition());
            ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            ColumnDefinitions.Add(new ColumnDefinition());
            RowDefinitions.Add(new RowDefinition());
            RowDefinitions.Add(new RowDefinition());
            if (left is not null) Add(left, HorizontalAlignment.Left);
            if (balances is not null) Add(balances, HorizontalAlignment.Center);
            Add(right, HorizontalAlignment.Right);

            var (controls, funds) = MeasureFullBar();
            _minimumSingleRowWidth = Math.Ceiling(Padding.Left + Padding.Right +
                2 * (controls.Width + ColumnSpacing) + funds.Width);
            _controlsHeight = Math.Ceiling(controls.Height);
            _fundsHeight = Math.Ceiling(funds.Height);
        }

        private void Add(FrameworkElement element, HorizontalAlignment alignment)
        {
            element.HorizontalAlignment = alignment;
            element.VerticalAlignment = VerticalAlignment.Center;
            Children.Add(element);
        }

        protected override Size MeasureOverride(Size available)
        {
            bool twoRows = available.Width < _minimumSingleRowWidth;
            if (_twoRows != twoRows)
            {
                _twoRows = twoRows;
                RowDefinitions[0].Height = new GridLength(twoRows ? _fundsHeight : Math.Max(_controlsHeight, _fundsHeight));
                RowDefinitions[1].Height = new GridLength(twoRows ? _controlsHeight : 0);
                RowSpacing = twoRows ? 6 : 0;
                int actionsRow = twoRows ? 1 : 0;
                int span = twoRows ? 3 : 1;
                if (_left is not null) Place(_left, actionsRow, 0, span);
                if (_balances is not null) Place(_balances, 0, twoRows ? 0 : 1, span);
                Place(_right, actionsRow, twoRows ? 0 : 2, span);
            }
            return base.MeasureOverride(available);
        }

        private static void Place(FrameworkElement element, int row, int column, int span)
        {
            SetRow(element, row);
            SetColumn(element, column);
            SetColumnSpan(element, span);
        }
    }

    private static (Size Controls, Size Funds) MeasureFullBar()
    {
        var navigation = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, Children =
            { ModeButton("キャンプ"), ModeButton("テーブル") } };
        var actions = AdventureActions(Button("冒険を中止"), IconButton(Symbol.More, "冒険のメニュー"),
            IconButton(Symbol.Setting, "設定"));
        var funds = Balances(int.MinValue, "", BalanceValue("", FormatMoney(int.MinValue)));
        var unconstrained = new Size(double.PositiveInfinity, double.PositiveInfinity);
        navigation.Measure(unconstrained);
        actions.Measure(unconstrained);
        funds.Measure(unconstrained);
        return (new Size(Math.Max(navigation.DesiredSize.Width, actions.DesiredSize.Width),
            Math.Max(navigation.DesiredSize.Height, actions.DesiredSize.Height)), funds.DesiredSize);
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
