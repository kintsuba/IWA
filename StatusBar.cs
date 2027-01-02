using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Media;
using Windows.Foundation;
using static IWA.LedgerTheme;

namespace IWA;

internal static class StatusBar
{
    private static ScenarioDiagnosticsWindow? _lastDiagnosticWindow;
    private static DiagnosticCapture? _lastDiagnosticCapture;
    internal static Border ForInn(InnView inn, bool camping, Action<bool> changeMode, Func<Task> showSettings,
        Func<Task>? editFunds, Action? toggleUtility = null, Action? toggleDebug = null,
        Action<PadFlyoutMenu>? registerPadMenu = null, Action? openDebugCheckpoints = null)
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
        PadNavigation.Register(camp, () => ChangeMode(true));
        PadNavigation.Register(table, () => ChangeMode(false));
        camp.Checked += (_, _) => ChangeMode(true);
        table.Checked += (_, _) => ChangeMode(false);
        camp.Unchecked += (_, _) => { if (selectedCamp) camp.IsChecked = true; };
        table.Unchecked += (_, _) => { if (!selectedCamp) table.IsChecked = true; };

        var modes = new StackPanel { Spacing = 4, Orientation = Orientation.Horizontal };
        modes.Children.Add(camp);
        modes.Children.Add(table);
        var balances = InnBalances(inn);
        if (editFunds is not null && (PartyFundsDialog.CanRedistribute(inn) || inn.SupportsUtilityRecords && !inn.HasCheckpoint && inn.MaxMoney is > 0))
        {
            var allocation = Button("振り分け", ButtonRole.Standard, accessibleName: "資金の振り分け");
            // The status bar keeps its dark surface even with the light ledger palette.
            allocation.Foreground = Ivory;
            allocation.Resources["ButtonBackgroundPointerOver"] = Brush(0x443A33);
            allocation.Resources["ButtonBackgroundPressed"] = Brush(0x514A3F);
            allocation.Resources["ButtonForegroundPointerOver"] = Ivory;
            allocation.Resources["ButtonForegroundPressed"] = Ivory;
            allocation.Resources["ButtonBorderBrushPressed"] = Edge;
            allocation.FocusVisualPrimaryBrush = Ivory;
            allocation.FocusVisualSecondaryBrush = StatusBackground;
            allocation.Margin = new Thickness(12, 0, 0, 0);
            void UpdateAllocation()
            {
                allocation.Visibility = PartyFundsDialog.IsAvailable(inn) ? Visibility.Visible : Visibility.Collapsed;
                allocation.Content = hasParty ? "振り分け" : "変更";
                AutomationProperties.SetName(allocation, hasParty ? "資金の振り分け" : "資金の変更");
            }
            allocation.Loaded += (_, _) => { NumericDisplay.OperationModeChanged += UpdateAllocation; UpdateAllocation(); };
            allocation.Unloaded += (_, _) => NumericDisplay.OperationModeChanged -= UpdateAllocation;
            UpdateAllocation();
            PadNavigation.Bind(allocation, async () =>
            {
                if (!PartyFundsDialog.IsAvailable(inn)) return;
                allocation.IsEnabled = false;
                try { await editFunds(); }
                finally { allocation.IsEnabled = true; }
            });
            balances.Children.Add(allocation);
        }
        var settings = SettingsButton(showSettings);
        if (toggleUtility is null && toggleDebug is null) return Create(modes, balances, settings);
        var menu = new MenuFlyout();
        var more = BarIconButton(Symbol.More, "宿のメニュー");
        AutomationProperties.SetAutomationId(more, "InnOperationMenu");
        more.Flyout = menu;
        var pad = new PadFlyoutMenu(menu, more, () => { });
        OperationModeMenu.Add(menu, () => !inn.HasCheckpoint, toggleUtility, toggleDebug, pad);
        if (openDebugCheckpoints is not null)
        {
            var debug = new MenuFlyoutItem { Text = "検証用の宿", FontFamily = UiFonts.For(FontRole.MenuItem) };
            AutomationProperties.SetAutomationId(debug, "InnDebugCheckpoints");
            debug.Click += (_, _) => openDebugCheckpoints();
            menu.Items.Add(debug);
            menu.Opening += (_, _) => debug.Visibility = NumericDisplay.Debug ? Visibility.Visible : Visibility.Collapsed;
        }
        var cases=new MenuFlyoutItem{Text="シナリオテスト",FontFamily=UiFonts.For(FontRole.MenuItem)};
        AutomationProperties.SetAutomationId(cases,"InnDebugCases");
        cases.Click+=async(_,_)=>await ScenarioCaseWindow.OpenAsync();
        menu.Items.Add(cases);menu.Opening+=(_,_)=>cases.Visibility=NumericDisplay.Debug&&EngineConnection.DebugCaseCapabilityAvailable?Visibility.Visible:Visibility.Collapsed;
        var lastDiagnostic=new MenuFlyoutItem{Text="前回の診断",FontFamily=UiFonts.For(FontRole.MenuItem)};
        AutomationProperties.SetAutomationId(lastDiagnostic,"InnLastDiagnostic");
        lastDiagnostic.Click+=(_,_)=>{
            if(DiagnosticCapture.Last is not {} capture)return;
            if(_lastDiagnosticWindow is {} existing){
                if(ReferenceEquals(_lastDiagnosticCapture,capture)){existing.Activate();return;}
                existing.Close();
            }
            var window=new ScenarioDiagnosticsWindow(capture);
            _lastDiagnosticWindow=window;_lastDiagnosticCapture=capture;
            window.Closed+=(_,_)=>{if(ReferenceEquals(_lastDiagnosticWindow,window)){_lastDiagnosticWindow=null;_lastDiagnosticCapture=null;}};
            window.Activate();
        };
        menu.Items.Add(lastDiagnostic);
        menu.Opening+=(_,_)=>lastDiagnostic.Visibility=NumericDisplay.Debug&&DiagnosticCapture.Last is not null?Visibility.Visible:Visibility.Collapsed;
        UpdateMenu.Attach(more, menu, pad);
        registerPadMenu?.Invoke(pad);
        PadNavigation.Register(more, pad.Show);
        var right = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 4, Children = { more, settings } };
        var bar = Create(modes, balances, right);
        if (openDebugCheckpoints is null) return bar;

        Button TrialAction(string text, string id)
        {
            var button = Button(text, ButtonRole.Subtle);
            button.Foreground = Ivory;
            button.Resources["ButtonBackgroundPointerOver"] = Brush(0x443A33);
            button.Resources["ButtonBackgroundPressed"] = Brush(0x514A3F);
            button.Resources["ButtonForegroundPointerOver"] = Ivory;
            button.FocusVisualPrimaryBrush = Ivory;
            button.FocusVisualSecondaryBrush = StatusBackground;
            AutomationProperties.SetAutomationId(button, id);
            right.Children.Insert(0, button);
            return button;
        }
        var tests = TrialAction("シナリオテスト", "InnTrialCases");
        var trials = TrialAction("検証用の宿", "InnTrialOpen");
        PadNavigation.Bind(tests, async () => await ScenarioCaseWindow.OpenAsync());
        PadNavigation.Bind(trials, openDebugCheckpoints);
        void RefreshTrialActions()
        {
            // Leave narrow layouts to the existing menu so the two money fields stay readable.
            bool show = NumericDisplay.Debug && bar.ActualWidth >= UiFonts.Size(FontRole.Button,16) * 62;
            trials.Visibility = show ? Visibility.Visible : Visibility.Collapsed;
            tests.Visibility = show && EngineConnection.DebugCaseCapabilityAvailable ? Visibility.Visible : Visibility.Collapsed;
        }
        RefreshTrialActions();
        bar.SizeChanged += (_, _) => RefreshTrialActions();
        bar.Loaded += (_, _) => { NumericDisplay.OperationModeChanged += RefreshTrialActions; RefreshTrialActions(); };
        bar.Unloaded += (_, _) => NumericDisplay.OperationModeChanged -= RefreshTrialActions;
        return bar;
    }

    internal static Button SettingsButton(Func<Task> showSettings)
    {
        var settings = BarIconButton(Symbol.Setting, "設定");
        PadNavigation.Bind(settings, async () => await showSettings());
        return settings;
    }

    internal static Button BarIconButton(Symbol symbol, string label)
    {
        var button = CompactIconButton(symbol, label);
        button.Foreground = Ivory;
        button.UseSystemFocusVisuals = true;
        button.FocusVisualPrimaryBrush = Ivory;
        button.FocusVisualSecondaryBrush = StatusBackground;
        return button;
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
        var shared = Balance("共有資金", BalanceValue(sharedId, FormatMoney(sharedMoney)));
        sharedBalance = shared;
        balances.Children.Add(shared);
        if (partyMoney is not null)
        {
            var purse = Balance("パーティ所持金", partyMoney);
            void UpdatePurse() => purse.Visibility = partyMoney.Text.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
            UpdatePurse();
            partyMoney.RegisterPropertyChangedCallback(TextBlock.TextProperty, (_, _) => UpdatePurse());
            void UpdateSpacing() => purse.Margin = new Thickness(
                shared.Visibility == Visibility.Visible ? 16 : 0, 0, 0, 0);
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

    private sealed class BarLayout : Panel
    {
        private const double SidePadding = 12;
        private const double VerticalPadding = 4;
        private const double ColumnGap = 8;
        private const double RowGap = 4;
        private static readonly Size Unconstrained = new(double.PositiveInfinity, double.PositiveInfinity);

        private readonly FrameworkElement? _left;
        private readonly Viewbox? _balances;
        private readonly FrameworkElement _right;
        private bool _twoRows;

        internal BarLayout(FrameworkElement? left, FrameworkElement? balances, FrameworkElement right)
        {
            _left = left;
            _right = right;
            if (left is not null) Children.Add(left);
            if (balances is not null)
            {
                _balances = new Viewbox { Child = balances, StretchDirection = StretchDirection.DownOnly };
                Children.Add(_balances);
            }
            Children.Add(right);
        }

        protected override Size MeasureOverride(Size available)
        {
            _left?.Measure(Unconstrained);
            _right.Measure(Unconstrained);
            double width = Math.Max(0, available.Width - 2 * SidePadding);
            _balances?.Measure(new Size(width, double.PositiveInfinity));

            var left = _left?.DesiredSize ?? default;
            var right = _right.DesiredSize;
            var funds = _balances?.DesiredSize ?? default;
            double controlsWidth = left.Width + right.Width + (left.Width > 0 ? ColumnGap : 0);
            double controlsHeight = Math.Max(left.Height, right.Height);
            // Reserve the wider side on both ends so the funds sit at the window center.
            double singleRowWidth = funds.Width > 0
                ? funds.Width + 2 * (Math.Max(left.Width, right.Width) + ColumnGap)
                : controlsWidth;
            _twoRows = funds.Width > 0 && singleRowWidth > width;
            double desiredWidth = _twoRows ? Math.Max(funds.Width, controlsWidth) : singleRowWidth;
            double height = _twoRows
                ? Math.Max(IconSize, funds.Height) + RowGap + controlsHeight
                : Math.Max(funds.Height, controlsHeight);
            return new Size(Math.Min(available.Width, desiredWidth + 2 * SidePadding), height + 2 * VerticalPadding);
        }

        protected override Size ArrangeOverride(Size finalSize)
        {
            var right = _right.DesiredSize;
            var funds = _balances?.DesiredSize ?? default;
            double fundsRowHeight = _twoRows ? Math.Max(IconSize, funds.Height) : finalSize.Height - 2 * VerticalPadding;
            double controlsTop = VerticalPadding + (_twoRows ? fundsRowHeight + RowGap : 0);
            double controlsHeight = finalSize.Height - controlsTop - VerticalPadding;
            Arrange(_balances, (finalSize.Width - funds.Width) / 2, VerticalPadding, fundsRowHeight);
            Arrange(_left, SidePadding, controlsTop, controlsHeight);
            Arrange(_right, finalSize.Width - SidePadding - right.Width, controlsTop, controlsHeight);
            return finalSize;
        }

        private static void Arrange(FrameworkElement? element, double x, double top, double rowHeight)
        {
            if (element is null) return;
            var size = element.DesiredSize;
            element.Arrange(new Rect(x, top + (rowHeight - size.Height) / 2, size.Width, size.Height));
        }
    }

    internal static ToggleButton ModeButton(string label)
    {
        var button = new PointerToggleButton
        {
            Content = label, FontFamily = UiFonts.For(FontRole.Tab), FontSize = UiFonts.Size(FontRole.Tab, 15),
            MinHeight = 36, Padding = new Thickness(9, 5, 9, 3), CornerRadius = new CornerRadius(6),
            Background = Clear, Foreground = Ivory,
            BorderBrush = Edge, BorderThickness = new Thickness(1), UseSystemFocusVisuals = true,
        };
        button.Resources["ToggleButtonBackgroundPointerOver"] = Brush(0x443A33);
        button.Resources["ToggleButtonBackgroundPressed"] = Brush(0x514A3F);
        button.Resources["ToggleButtonForegroundPointerOver"] = Ivory;
        button.Resources["ToggleButtonBackgroundChecked"] = ModeSelection;
        button.Resources["ToggleButtonBackgroundCheckedPointerOver"] = ModeSelectionHover;
        button.Resources["ToggleButtonBackgroundCheckedPressed"] = ModeSelectionPressed;
        button.Resources["ToggleButtonBorderBrushChecked"] = ModeSelectionOutline;
        button.Resources["ToggleButtonBorderBrushCheckedPointerOver"] = ModeSelectionOutline;
        button.Resources["ToggleButtonBorderBrushCheckedPressed"] = ModeSelectionOutline;
        button.Resources["ToggleButtonForegroundDisabled"] = Brush(0xB5AA9E);
        button.Resources["ToggleButtonBorderBrushDisabled"] = Brush(0x796D63);
        ApplyFocusPalette(button);
        button.Checked += (_, _) => button.FontWeight = Microsoft.UI.Text.FontWeights.SemiBold;
        button.Unchecked += (_, _) => button.FontWeight = Microsoft.UI.Text.FontWeights.Normal;
        button.Resources["ToggleButtonForegroundChecked"] = ModeInk;
        button.Resources["ToggleButtonForegroundCheckedPointerOver"] = ModeInk;
        button.Resources["ToggleButtonForegroundCheckedPressed"] = ModeInk;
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

    private static Border Balance(string label, TextBlock value)
    {
        var content = new StackPanel
        {
            Orientation = Orientation.Horizontal, Spacing = 6, VerticalAlignment = VerticalAlignment.Center
        };
        var caption = Text(label, 13, Brush(0xE5D2B5), role: FontRole.Status);
        caption.VerticalAlignment = value.VerticalAlignment = VerticalAlignment.Center;
        content.Children.Add(caption);
        content.Children.Add(value);
        ApplyBalanceTypography(content);
        return new Border { Child = content };
    }

    private static void ApplyBalanceTypography(StackPanel content)
    {
        // The caption and value have different font sizes and the ink must
        // sit at the same vertical center in both one- and two-row bars.
        var family = UiFonts.For(FontRole.Status);
        foreach (var text in content.Children.OfType<TextBlock>())
        {
            if (text.FontFamily.Source != family.Source) text.FontFamily = family;
            double optical = family.Source == "Yu Mincho" ? .15 : -.10;
            double y = Math.Round(text.FontSize * optical, 1);
            if (text.RenderTransform is not TranslateTransform offset || offset.Y != y)
                text.RenderTransform = new TranslateTransform { Y = y };
        }
    }
}
