using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Media;
using static IWA.LedgerTheme;

namespace IWA;

internal static class InnStatusBar
{
    internal static Border Create(InnView inn, bool camping, Action<bool> changeMode, Func<Task> showSettings)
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

        var modes = new StackPanel
        {
            Spacing = 4, Orientation = Orientation.Horizontal,
            HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center
        };
        modes.Children.Add(camp);
        modes.Children.Add(table);
        var settings = IconButton(Symbol.Setting, "設定");
        settings.Click += async (_, _) => await showSettings();
        modes.Children.Add(settings);

        var shared = Balance("共有資金", "InnSharedMoney", inn.SharedMoney, 0x2C372F, HorizontalAlignment.Left);
        var purse = Balance("パーティ所持金", "InnPartyMoney", inn.PartyMoney, 0x2E3042, HorizontalAlignment.Right);
        purse.Visibility = hasParty ? Visibility.Visible : Visibility.Collapsed;
        var row = new Grid { ColumnSpacing = 10, RowSpacing = 6, Padding = new Thickness(12, 6, 12, 6) };
        row.ColumnDefinitions.Add(new ColumnDefinition());
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        row.ColumnDefinitions.Add(new ColumnDefinition());
        row.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        row.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        row.Children.Add(shared);
        row.Children.Add(modes);
        row.Children.Add(purse);
        Grid.SetColumn(purse, 2);
        row.SizeChanged += (_, args) =>
        {
            double minimum = UiFonts.Size(FontRole.Tab, 192) + 2 * UiFonts.Size(FontRole.Status, 126) + 88;
            bool narrow = args.NewSize.Width < minimum;
            Grid.SetColumn(modes, narrow ? 0 : 1);
            Grid.SetColumnSpan(modes, narrow ? 3 : 1);
            Grid.SetRow(shared, narrow ? 1 : 0);
            Grid.SetRow(purse, narrow ? 1 : 0);
            // Collapse the empty second row in wide mode, including its gutter.
            row.RowSpacing = narrow ? 6 : 0;
            row.ColumnSpacing = narrow ? 4 : 10;
            row.Padding = new Thickness(narrow ? 8 : 12, 6, narrow ? 8 : 12, 6);
        };
        return new Border
        {
            Child = row, Background = new SolidColorBrush(BindingColor),
            BorderBrush = Edge, BorderThickness = new Thickness(0, 1, 0, 0)
        };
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
        button.Resources["ToggleButtonBackgroundChecked"] = Brush(0xE6D2AE);
        button.Resources["ToggleButtonBackgroundCheckedPointerOver"] = Brush(0xF1DFBD);
        button.Resources["ToggleButtonForegroundChecked"] = Ink;
        button.Resources["ToggleButtonForegroundCheckedPointerOver"] = Ink;
        return button;
    }

    private static Border Balance(string label, string id, int amount, uint background, HorizontalAlignment alignment)
    {
        var value = Text($"{amount:N0} SP", 17, Ivory, role: FontRole.Status);
        value.TextWrapping = TextWrapping.NoWrap;
        AutomationProperties.SetAutomationId(value, id);
        var content = new StackPanel();
        content.Children.Add(Text(label, 13, Brush(0xE5D2B5), role: FontRole.Status));
        content.Children.Add(value);
        var badge = new Border
        {
            HorizontalAlignment = alignment, MinWidth = 100, Child = content,
            Background = Brush(background), BorderBrush = Edge, BorderThickness = new Thickness(1),
            Padding = new Thickness(9, 3, 9, 3), CornerRadius = new CornerRadius(2)
        };
        return badge;
    }
}
