using CommunityToolkit.WinUI.Animations;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Automation.Peers;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Animation;
using static IWA.LedgerTheme;

namespace IWA;

internal sealed class BattleRoundBadge : Grid
{
    private readonly TextBlock _battleName = Text("", 13, Muted, role: FontRole.Status, preferMincho: true);
    private readonly TextBlock _label = Text("", 17, Ink, role: FontRole.Status, preferMincho: true);
    private readonly Grid _sheet = new();
    private readonly TranslateTransform _slide = new();
    private readonly RectangleGeometry _clip = new();
    private readonly Button _toggle;
    private readonly FontIcon _toggleIcon;
    private readonly BoardPadPrompt _padPrompt;
    private readonly Action<bool> _save;
    private Storyboard? _animation;
    private bool _collapsed;

    internal BattleRoundBadge(bool collapsed, Action<bool> save)
    {
        _collapsed = collapsed;
        _save = save;
        HorizontalAlignment = HorizontalAlignment.Left;
        VerticalAlignment = VerticalAlignment.Top;
        Margin = new Thickness(8, 4, 0, 4);
        Clip = _clip;
        Visibility = Visibility.Collapsed;

        _toggle = StepIconButton(false, "ラウンド表示を折りたたむ", Toggle);
        _toggle.Foreground = Ink;
        _toggleIcon = (FontIcon)_toggle.Content;
        _toggle.Width = _toggle.MinWidth = 32;
        _toggle.MinHeight = 48;
        _toggle.VerticalAlignment = VerticalAlignment.Stretch;
        _toggle.Resources["ButtonBackgroundPointerOver"] = PaperHover;
        _toggle.Resources["ButtonBackgroundPressed"] = PaperPressed;
        _toggle.Resources["ButtonForegroundPointerOver"] = Ink;
        _toggle.Resources["ButtonForegroundPressed"] = Ink;
        AutomationProperties.SetAutomationId(_toggle, "BattleRoundToggle");
        _padPrompt = new BoardPadPrompt(_toggle, PadAction.ScrollUp);
        AutomationProperties.SetAutomationId(_label, "BattleRoundLabel");
        AutomationProperties.SetAutomationId(_battleName, "BattleRoundName");
        _battleName.MaxWidth = 210;
        _battleName.TextWrapping = TextWrapping.NoWrap;
        _battleName.TextTrimming = TextTrimming.CharacterEllipsis;
        _label.TextWrapping = TextWrapping.NoWrap;
        _label.FontWeight = Microsoft.UI.Text.FontWeights.SemiBold;
        UiFonts.CompactBattleLine(_battleName);
        UiFonts.CompactBattleLine(_label);
        var caption = new StackPanel
        {
            Spacing = 2, Margin = new Thickness(10, 6, 8, 6),
            VerticalAlignment = VerticalAlignment.Center, IsHitTestVisible = false,
            Children =
            {
                _battleName, _label
            }
        };

        _sheet.RenderTransform = _slide;
        _sheet.ColumnDefinitions.Add(new() { Width = GridLength.Auto });
        _sheet.ColumnDefinitions.Add(new() { Width = GridLength.Auto });
        var paper = new Border
        {
            Background = RoundBadgePaper, BorderBrush = Edge, BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(4), IsHitTestVisible = false
        };
        SetColumnSpan(paper, 2);
        SetColumn(_toggle, 1);
        _sheet.Children.Add(paper);
        _sheet.Children.Add(caption);
        _sheet.Children.Add(_toggle);
        Children.Add(_sheet);
        _sheet.SizeChanged += (_, _) =>
        {
            _clip.Rect = new Windows.Foundation.Rect(0, 0, _sheet.ActualWidth, _sheet.ActualHeight);
            Position(animate: false);
        };
        Unloaded += (_, _) => Position(animate: false);
    }

    internal void FitToWidth(double width)
    {
        _battleName.MaxWidth = Math.Clamp(width * 0.45 - 105, 92, 210);
    }

    internal void Display(string? battleName, int? round)
    {
        Visibility = round.HasValue ? Visibility.Visible : Visibility.Collapsed;
        if (round is not int number) return;
        _battleName.Text = battleName?.Trim() ?? "";
        _battleName.Visibility = _battleName.Text.Length == 0 ? Visibility.Collapsed : Visibility.Visible;
        _label.Text = $"第{number}ラウンド";
        UpdateControl();
    }

    internal bool IsToggleSource(DependencyObject? source)
    {
        for (; source is not null && source != this; source = VisualTreeHelper.GetParent(source))
            if (source == _toggle) return true;
        return false;
    }

    internal void SetPadProfile(PadButtonProfile? profile) => _padPrompt.SetProfile(profile);
    internal void ToggleFromPad() { if (Visibility == Visibility.Visible) Toggle(); }

    private void Toggle()
    {
        _collapsed = !_collapsed;
        UpdateControl();
        Position(animate: true);
        _save(_collapsed);
    }

    private void UpdateControl()
    {
        string action = _collapsed ? "ラウンド表示を開く" : "ラウンド表示を折りたたむ";
        _toggleIcon.Glyph = _collapsed ? "\uE76C" : "\uE76B";
        AutomationProperties.SetName(_toggle, action);
        string caption = _battleName.Text.Length == 0 ? _label.Text : $"{_battleName.Text} · {_label.Text}";
        AutomationProperties.SetHelpText(_toggle, caption);
        var view = _collapsed ? AccessibilityView.Raw : AccessibilityView.Content;
        AutomationProperties.SetAccessibilityView(_label, view);
        AutomationProperties.SetAccessibilityView(_battleName, view);
    }

    private void Position(bool animate)
    {
        double from = _slide.X;
        _animation?.Stop();
        _animation = null;
        double to = _collapsed ? -_sheet.ColumnDefinitions[0].ActualWidth : 0;
        _slide.X = to;
        if (!animate || !CardMotion.Enabled || Math.Abs(from - to) < 0.1) return;

        _animation = new Storyboard();
        _animation.Children.Add(_slide.CreateDoubleAnimation(nameof(TranslateTransform.X), to, from, delay: null,
            duration: TimeSpan.FromMilliseconds(175), fillBehavior: FillBehavior.Stop,
            easing: new CubicEase { EasingMode = EasingMode.EaseOut }));
        _animation.Begin();
    }
}
