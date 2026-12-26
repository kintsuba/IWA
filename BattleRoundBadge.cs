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
    private readonly TextBlock _battleName = Text("", 13, Brush(0xC8C3B7), role: FontRole.Status);
    private readonly TextBlock _label = Text("", 17, Ivory, role: FontRole.Status);
    private readonly Grid _sheet = new();
    private readonly TranslateTransform _slide = new();
    private readonly RectangleGeometry _clip = new();
    private readonly Button _toggle;
    private readonly Action<bool> _save;
    private Storyboard? _animation;
    private bool _collapsed;

    internal BattleRoundBadge(bool collapsed, Action<bool> save)
    {
        _collapsed = collapsed;
        _save = save;
        HorizontalAlignment = HorizontalAlignment.Left;
        VerticalAlignment = VerticalAlignment.Top;
        Clip = _clip;
        Visibility = Visibility.Collapsed;

        _toggle = StepIconButton(false, "ラウンド表示を折りたたむ", Toggle);
        _toggle.Foreground = Ivory;
        _toggle.Width = _toggle.MinWidth = 32;
        _toggle.MinHeight = 48;
        _toggle.VerticalAlignment = VerticalAlignment.Stretch;
        _toggle.Resources["ButtonBackgroundPointerOver"] = Brush(0x43413E);
        _toggle.Resources["ButtonBackgroundPressed"] = Brush(0x514A43);
        _toggle.Resources["ButtonForegroundPointerOver"] = Ivory;
        _toggle.Resources["ButtonForegroundPressed"] = Ivory;
        AutomationProperties.SetAutomationId(_toggle, "BattleRoundToggle");
        AutomationProperties.SetAutomationId(_label, "BattleRoundLabel");
        AutomationProperties.SetAutomationId(_battleName, "BattleRoundName");
        _battleName.MaxWidth = 210;
        _battleName.TextWrapping = TextWrapping.NoWrap;
        _battleName.TextTrimming = TextTrimming.CharacterEllipsis;
        _label.TextWrapping = TextWrapping.NoWrap;
        var caption = new StackPanel
        {
            Spacing = 0, Margin = new Thickness(12, 4, 8, 4),
            VerticalAlignment = VerticalAlignment.Center, IsHitTestVisible = false,
            Children =
            {
                _battleName, _label,
                new Border
                {
                    Background = Brush(0xB7AD97), Width = 25, Height = 1,
                    HorizontalAlignment = HorizontalAlignment.Left,
                    Margin = new Thickness(0, 1, 0, 0)
                }
            }
        };

        _sheet.RenderTransform = _slide;
        _sheet.ColumnDefinitions.Add(new() { Width = GridLength.Auto });
        _sheet.ColumnDefinitions.Add(new() { Width = GridLength.Auto });
        var paper = new Border
        {
            Background = new SolidColorBrush(Windows.UI.Color.FromArgb(228, 36, 37, 39)),
            CornerRadius = new CornerRadius(0, 5, 5, 0), IsHitTestVisible = false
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

    internal void FitToWidth(double width, double? gutter = null)
    {
        double labelWidth = gutter is double maximum ? Math.Max(0, maximum - 52) : double.PositiveInfinity;
        _battleName.MaxWidth = Math.Min(Math.Clamp(width * 0.45 - 105, 92, 210), labelWidth);
        _label.MaxWidth = labelWidth;
        _label.TextTrimming = gutter.HasValue ? TextTrimming.CharacterEllipsis : TextTrimming.None;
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
        ((FontIcon)_toggle.Content).Glyph = _collapsed ? "\uE76C" : "\uE76B";
        AutomationProperties.SetName(_toggle, action);
        string caption = _battleName.Text.Length == 0 ? _label.Text : $"{_battleName.Text} · {_label.Text}";
        AutomationProperties.SetHelpText(_toggle, caption);
        var view = _collapsed ? AccessibilityView.Raw : AccessibilityView.Content;
        AutomationProperties.SetAccessibilityView(_label, view);
        AutomationProperties.SetAccessibilityView(_battleName, view);
        ToolTipService.SetToolTip(_toggle, $"{caption} · {action}");
    }

    private void Position(bool animate)
    {
        double from = _slide.X;
        _animation?.Stop();
        _animation = null;
        double to = _collapsed ? -_sheet.ColumnDefinitions[0].ActualWidth : 0;
        _slide.X = to;
        if (!animate || !CardMotion.Enabled || Math.Abs(from - to) < 0.1) return;

        var movement = new DoubleAnimation
        {
            From = from, To = to, Duration = TimeSpan.FromMilliseconds(175), FillBehavior = FillBehavior.Stop,
            EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut }
        };
        Storyboard.SetTarget(movement, _slide);
        Storyboard.SetTargetProperty(movement, nameof(TranslateTransform.X));
        _animation = new Storyboard();
        _animation.Children.Add(movement);
        _animation.Begin();
    }
}
