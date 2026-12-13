using Microsoft.UI.Composition;
using Microsoft.UI.Input;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Automation.Peers;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Windows.Foundation;
using static IWA.LedgerTheme;

namespace IWA;

internal sealed class CardFace : Grid
{
    internal const double DefaultWidth = 132;
    private static readonly SolidColorBrush NormalEdge = Brush(0x5C4136);
    private static readonly SolidColorBrush HoverEdge = Brush(0xCB963E);
    private static readonly SolidColorBrush FocusEdge = Brush(0x7C9BDE);
    private static readonly SolidColorBrush SelectedEdge = Brush(0xA591DD);
    private static readonly SolidColorBrush TargetEdge = Brush(0xFFD566);
    private static readonly SolidColorBrush Transparent = new(Microsoft.UI.Colors.Transparent);

    private readonly string _name;
    private readonly TextBlock _caption;
    private readonly Border _nameBand;
    private readonly FrameworkElement _art;
    private readonly Border _targetMark;
    private bool _unavailable;
    private bool _selected;
    private bool _target;
    private bool _hovered;
    private bool _focused;

    internal CardFace(string name, FrameworkElement art, bool portrait = false, string status = "", string count = "")
    {
        _name = name;
        Background = CardPaper;
        BorderThickness = new Thickness(2);
        BorderBrush = NormalEdge;
        RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        RowDefinitions.Add(new RowDefinition());
        RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

        var texture = ClassicPictures.Picture("NORMAL", CompositionStretch.Fill);
        texture.Opacity = 0.37;
        SetRowSpan(texture, 3);
        Children.Add(texture);

        _caption = Text(name, 17, role: FontRole.CardCaption);
        _caption.FontWeight = Microsoft.UI.Text.FontWeights.SemiBold;
        _caption.TextAlignment = TextAlignment.Center;
        _caption.TextWrapping = TextWrapping.NoWrap;
        _caption.TextTrimming = TextTrimming.CharacterEllipsis;
        _nameBand = new Border
        {
            Child = _caption, Background = CaptionPaper, BorderBrush = Edge,
            BorderThickness = new Thickness(0, 0, 0, 1), Padding = new Thickness(3, 0, 3, 0),
            IsHitTestVisible = false
        };
        Children.Add(_nameBand);
        _targetMark = new Border { BorderBrush = TargetEdge, BorderThickness = new Thickness(0, 2, 0, 0),
            IsHitTestVisible = false, Visibility = Visibility.Collapsed };
        Children.Add(_targetMark);

        _art = art is SymbolIcon icon ? new Viewbox { Child = icon } : art;
        _art.Margin = new Thickness(portrait ? 0 : 4);
        _art.IsHitTestVisible = false;
        SetRow(_art, 1);
        Children.Add(_art);

        if (status.Length > 0 || count.Length > 0)
        {
            var marks = new Grid { IsHitTestVisible = false };
            marks.ColumnDefinitions.Add(new ColumnDefinition());
            marks.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            if (status.Length > 0) marks.Children.Add(Badge(status, HorizontalAlignment.Left));
            if (count.Length > 0)
            {
                var quantity = Badge(count, HorizontalAlignment.Right);
                SetColumn(quantity, 1);
                marks.Children.Add(quantity);
            }
            SetRow(marks, 2);
            Children.Add(marks);
        }

        SizeChanged += (_, args) => FitCaption(args.NewSize.Width);
        FitCaption(DefaultWidth);
    }

    internal static Grid Command(string name, string picture, Action? action, FrameworkElement? art = null)
    {
        art ??= ClassicPictures.HasPicture(picture)
            ? ClassicPictures.Picture(picture, CompositionStretch.Uniform)
            : Icon(picture switch
            {
                "COMMAND0" or "COMMAND4" => Symbol.Play,
                "COMMAND1" => Symbol.Back,
                "COMMAND2" => Symbol.Library,
                "COMMAND3" => Symbol.Pictures,
                "COMMAND5" or "COMMAND7" => Symbol.Folder,
                "COMMAND6" => Symbol.Document,
                "COMMAND9" => Symbol.Pause,
                "COMMAND10" => Symbol.Remove,
                "COMMAND11" => Symbol.Save,
                _ => Symbol.Contact
            });
        var face = new CardFace(name, art);
        var button = face.CreateButton();
        button.IsEnabled = action is not null;
        face.SetState(unavailable: action is null);
        if (action is not null) button.Click += (_, _) => action();
        return face.Frame(button);
    }

    internal Button CreateButton() => new CardButton
    {
        Content = this,
        Padding = new Thickness(0),
        BorderThickness = new Thickness(0),
        Background = Transparent,
        CornerRadius = new CornerRadius(0),
        HorizontalAlignment = HorizontalAlignment.Stretch,
        VerticalAlignment = VerticalAlignment.Stretch,
        HorizontalContentAlignment = HorizontalAlignment.Stretch,
        VerticalContentAlignment = VerticalAlignment.Stretch,
        UseSystemFocusVisuals = true
    };

    internal Grid Frame(Button? button = null, double width = DefaultWidth)
    {
        FrameworkElement element = button is null ? this : button;
        var frame = WithShadow(element, blur: 8, depth: 4);
        frame.Background = Transparent;
        Resize(frame, width);
        AutomationProperties.SetName(element, _name);
        if (button is not null) AutomationProperties.SetAccessibilityView(_caption, AccessibilityView.Raw);
        ToolTipService.SetToolTip(button is { IsEnabled: true } ? button : frame, _name);
        frame.PointerEntered += (_, _) => { _hovered = true; UpdateAppearance(); };
        frame.PointerExited += (_, _) => { _hovered = false; UpdateAppearance(); };
        frame.Unloaded += (_, _) => { _hovered = _focused = false; UpdateAppearance(); };
        if (button is not null)
        {
            button.GotFocus += (_, _) => { _focused = button.FocusState == FocusState.Keyboard; UpdateAppearance(); };
            button.LostFocus += (_, _) => { _focused = false; UpdateAppearance(); };
        }
        return frame;
    }

    // Classic's NORMAL.png card face is 80 × 110.
    internal static double HeightFor(double width) => width * 11 / 8;

    internal static void Resize(FrameworkElement frame, double width)
    {
        frame.Width = width;
        frame.Height = HeightFor(width);
    }

    internal void SetState(bool unavailable = false, bool selected = false, bool target = false)
    {
        _unavailable = unavailable;
        _selected = selected;
        _target = target;
        UpdateAppearance();
    }

    private void UpdateAppearance()
    {
        BorderBrush = _selected ? SelectedEdge : _target ? TargetEdge :
            _focused ? FocusEdge : _hovered && !_unavailable ? HoverEdge : NormalEdge;
        _targetMark.Visibility = _selected && _target ? Visibility.Visible : Visibility.Collapsed;
        _nameBand.Background = _focused ? Selection : _hovered && !_unavailable ? PaperHover : CaptionPaper;
        _caption.Foreground = _unavailable ? Muted : Ink;
        _art.Opacity = _unavailable ? 0.52 : 1;
    }

    private void FitCaption(double width)
    {
        if (width <= 0) return;
        double size = UiFonts.Size(FontRole.CardCaption, Math.Clamp(width * 0.13, 10, 17));
        _nameBand.Height = Math.Ceiling(size * 1.5) + 4;
        _caption.FontSize = size;
        _caption.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
        double available = Math.Max(0, width - BorderThickness.Left - BorderThickness.Right -
            _nameBand.Padding.Left - _nameBand.Padding.Right);
        if (_caption.DesiredSize.Width > available)
            _caption.FontSize = Math.Max(size * 0.82, size * available / _caption.DesiredSize.Width);
        if (_art is Viewbox fallback) fallback.MaxWidth = fallback.MaxHeight = Math.Clamp(width * 0.36, 20, 48);
    }

    private static Border Badge(string value, HorizontalAlignment alignment)
    {
        var text = Text(value, 11, Ivory, role: FontRole.Status);
        text.TextWrapping = TextWrapping.NoWrap;
        text.TextTrimming = TextTrimming.CharacterEllipsis;
        AutomationProperties.SetAccessibilityView(text, AccessibilityView.Raw);
        return new Border { Child = text, Background = Seal, Padding = new Thickness(3, 1, 3, 1),
            HorizontalAlignment = alignment };
    }

    private sealed class CardButton : Button
    {
        internal CardButton() => ProtectedCursor = InputSystemCursor.Create(InputSystemCursorShape.Hand);
    }
}
