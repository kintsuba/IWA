using CommunityToolkit.WinUI;
using Microsoft.UI.Composition;
using Microsoft.UI.Input;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Automation.Peers;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Windows.Foundation;
using static IWA.LedgerTheme;

namespace IWA;

internal readonly record struct CardUses(string? Kind, uint? Remaining, uint? Maximum, bool Recycle)
{
    // Reboot の get_uselimit_level と同じく、満タンの判定を残り1回より優先する。
    internal int? SkillMark => Kind != "skill" || Maximum is not > 0 || Remaining is null ? null :
        Remaining >= Maximum ? 4 : Remaining == 1 ? 1 : Remaining > Maximum / 2 ? 3 : Remaining > 0 ? 2 : 0;
    internal bool Numbered => Remaining.HasValue &&
        (Kind is "item" or "beast" || NumericDisplay.ShowNumbers && Kind is "skill" or "summon");
    internal string Description => Numbered ? Kind == "skill" && Maximum is > 0
        ? $"残り {Remaining}/{Maximum} 回" : $"残り {Remaining} 回" + (Recycle ? "（リサイクル）" : "") :
        SkillMark switch { 4 => "残量　満タン", 3 => "残量　多い", 2 => "残量　少ない",
            1 => "残量　わずか", 0 => "残量　なし", _ => "" };
}

internal sealed partial class CardFace : Grid
{
    internal const double DefaultWidth = 132;
    private static readonly SolidColorBrush NormalEdge = Brush(0x575550);
    private static readonly SolidColorBrush HoverEdge = Brush(0xCB963E);
    private static readonly SolidColorBrush FocusEdge = Brush(0x7C9BDE);
    private static readonly SolidColorBrush SelectedEdge = Brush(0x87683E);
    private static readonly SolidColorBrush DefaultSelectedOutline = Brush(DefaultSelectionLight);
    private static readonly SolidColorBrush DisabledCardEdge = Brush(0x88847D);
    private static readonly SolidColorBrush TargetEdge = Brush(0xFFD566);
    private static readonly SolidColorBrush Transparent = new(Microsoft.UI.Colors.Transparent);

    private readonly string _name;
    private readonly bool _portrait;
    private readonly TextBlock _caption;
    private readonly Border _nameBand;
    private readonly Grid? _levelLayers;
    private SolidColorBrush? _injuryPaper;
    private readonly List<FrameworkElement> _healthLayers = [];
    private Border? _healthStrip;
    private Viewbox? _healthReadout;
    private bool _partyHealth;
    private (string Injury, int? Hp, int? Maximum, int? Segments, bool Numeric, bool HiddenEnemy, bool ExposedEnemy)? _healthView;
    private IReadOnlyList<BattleEffect> _healthEffects = [];
    private FrameworkElement? _reverseLayer;
    private bool _fieldConcealed;
    private AccessibilityView? _fieldNormalAccessibility;
    private readonly FrameworkElement _art;
    private readonly Border _targetMark;
    private readonly Border _selectedOutline;
    private static readonly SolidColorBrush UncheckedBatchPaper = Brush(0xF3EBDD);
    private Border? _batchMark;
    private bool _unavailable;
    private bool _menuCommand;
    private bool _selected;
    private bool _target;
    private bool _hovered;
    private bool _focused;
    private CardNamePreview? _preview;
    private Border? _battleOutline, _handSelectionMark, _accentSelectionMark;
    private bool _accentSelection, _battleSelection, _battleHighlights;
    private Grid? _actorMarker, _assignedMarker;
    private Border? _inspectionMark;
    private Button? _inspectButton;
    private Grid? _frame;
    private readonly TranslateTransform _handLift = new();

    internal CardFace(string name, FrameworkElement art, bool portrait = false, string status = "", string count = "",
        CardUses uses = default, CardNameStyle? sampleStyle = null, int? innLevel = null)
    {
        _name = name;
        _portrait = portrait;
        Background = CharacterCardPaper;
        BorderThickness = new Thickness(2);
        BorderBrush = NormalEdge;
        RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        RowDefinitions.Add(new RowDefinition());
        RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

        var texture = ClassicPictures.Picture("NORMAL", CompositionStretch.Fill);
        texture.Opacity = 0.16;
        SetRowSpan(texture, 3);
        Children.Add(texture);

        _caption = Caption(name.Replace("\r\n", " ").Replace('\r', ' ').Replace('\n', ' '));
        _caption.TextAlignment = TextAlignment.Left;
        _captionLayers.Children.Add(_caption);
        _nameBand = new Border
        {
            Child = _captionLayers, Padding = new Thickness(3, 0, 3, 0), IsHitTestVisible = false
        };
        _targetMark = new Border { BorderBrush = TargetEdge, BorderThickness = new Thickness(0, 2, 0, 0),
            IsHitTestVisible = false, Visibility = Visibility.Collapsed };

        if (art is SymbolIcon fallbackIcon)
            fallbackIcon.Foreground = Brush(0x625E56);
        _art = art is SymbolIcon icon ? new Viewbox { Child = icon } : art;
        _art.IsHitTestVisible = false;
        _art.Margin = new Thickness(_art is ScenarioArtViewport ? -2 : portrait ? 0 : 4);
        SetRowSpan(_art, 3);
        Children.Add(_art);
        SetRowSpan(_fade, 3);
        Children.Add(_fade);
        Children.Add(_nameBand);
        if (innLevel is int level)
        {
            _levelLayers = new Grid { HorizontalAlignment = HorizontalAlignment.Right,
                VerticalAlignment = VerticalAlignment.Top, IsHitTestVisible = false };
            var label = Caption($"Lv. {level}");
            AutomationProperties.SetAccessibilityView(label, AccessibilityView.Raw);
            _levelLayers.Children.Add(label);
            SetRowSpan(_levelLayers, 3);
            Children.Add(_levelLayers);
        }
        Children.Add(_targetMark);
        _selectedOutline = new Border { BorderBrush = DefaultSelectedOutline, BorderThickness = new Thickness(2),
            IsHitTestVisible = false, Visibility = Visibility.Collapsed };
        SetRowSpan(_selectedOutline, 3);
        Children.Add(_selectedOutline);
        AutomationProperties.SetAccessibilityView(_selectedOutline, AccessibilityView.Raw);
        ApplyNameStyle(sampleStyle ?? _nameStyle);
        if (sampleStyle is null)
        {
            Loaded += (_, _) =>
            {
                ApplyNameStyle(_nameStyle);
                NameStyleChanged += ApplyNameStyle;
            };
            Unloaded += (_, _) => NameStyleChanged -= ApplyNameStyle;
        }

        if (uses.Remaining.HasValue)
        {
            FrameworkElement? badge = null;
            void UpdateUses()
            {
                if (badge is not null) Children.Remove(badge);
                badge = null;
                if (uses.Numbered)
                {
                    string label = uses.Kind == "skill" && uses.Maximum is > 0
                        ? $"{uses.Remaining}/{uses.Maximum}" : uses.Remaining.ToString()!;
                    var number = Badge(label, HorizontalAlignment.Left);
                    number.VerticalAlignment = VerticalAlignment.Bottom;
                    number.Background = Binding;
                    if (uses.Recycle) ((TextBlock)number.Child).Foreground = Brush(0xFFDE46);
                    number.IsHitTestVisible = false;
                    SetRow(number, 1);
                    if (status.Length == 0) SetRowSpan(number, 2);
                    badge = number;
                }
                else if (uses.SkillMark is int mark)
                {
                    badge = SkillStone(mark);
                    SetRow(badge, 1);
                }
                if (badge is not null) Children.Add(badge);
                if (uses.Kind == "skill" && this.FindAscendant<Button>() is { } button)
                    AutomationProperties.SetItemStatus(button, status.Length != 0 ? status : uses.Description);
            }
            UpdateUses();
            if (uses.Kind == "skill")
            {
                Loaded += (_, _) => { UpdateUses(); NumericDisplay.Changed += UpdateUses; };
                Unloaded += (_, _) => NumericDisplay.Changed -= UpdateUses;
            }
        }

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

    private static Border SkillStone(int mark)
    {
        string image = $"HAND{mark + 5}";
        var gem = ClassicPictures.HasPicture(image)
            ? ClassicPictures.Picture(image, CompositionStretch.Uniform)
            : new Border
            {
                CornerRadius = new CornerRadius(8),
                Background = Brush(mark switch { 4 => 0xFF4338, 3 => 0xDB1616, 2 => 0x911113, 1 => 0x500C0C, _ => 0x101010 })
            };
        var setting = new Border
        {
            Background = Brush(0xC39A55), CornerRadius = new CornerRadius(10),
            Padding = new Thickness(1), Child = gem
        };
        return new Border
        {
            Width = 21, Height = 21, CornerRadius = new CornerRadius(11),
            BorderBrush = NormalEdge, BorderThickness = new Thickness(1), Child = setting,
            HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Bottom,
            Margin = new Thickness(3), IsHitTestVisible = false
        };
    }

    internal void ShowHealth(string injury, int? hp, int? maximum, IReadOnlyList<BattleEffect> effects,
        bool allowNumeric = true, int? hpSegments = null, bool hiddenEnemy = false, bool exposedEnemy = false)
    {
        bool numeric = allowNumeric && NumericDisplay.ShowNumbers;
        var view = (injury, hp, maximum, hpSegments, numeric, hiddenEnemy, exposedEnemy);
        if (_healthView == view && _healthEffects.SequenceEqual(effects)) return;
        foreach (var layer in _healthLayers) Children.Remove(layer);
        _healthLayers.Clear();
        _healthStrip = null;
        _healthReadout = null;
        _partyHealth = !hiddenEnemy && !exposedEnemy;
        _healthView = view;
        _healthEffects = effects.ToArray();

        void AddHealthLayer(FrameworkElement layer, int row)
        {
            SetRow(layer, row);
            Children.Add(layer);
            _healthLayers.Add(layer);
        }

        // Conscious injuries belong to the life bar, not the character art.
        // Preserve the original unmistakable unconscious-card treatment.
        _injuryPaper = injury == "意識不明" ? FaintPaper : null;
        Background = _injuryPaper ?? CharacterCardPaper;
        UpdateAppearance();
        if (_injuryPaper is not null)
        {
            // A party portrait extends behind both captions. Tint all of it, below the text.
            void Shade(Border shade)
            {
                if (!_partyHealth) { AddHealthLayer(shade, 1); return; }
                SetRowSpan(shade, 3);
                Children.Insert(Children.IndexOf(_fade), shade);
                _healthLayers.Add(shade);
            }
            Shade(new Border { Background = _injuryPaper, Opacity = 0.48, IsHitTestVisible = false });
            Shade(new Border { Background = Brush(0x000000), Opacity = 0.28, IsHitTestVisible = false });
        }
        if (effects.Count > 0) AddHealthLayer(BattleEffect.Row(effects), 1);

        if (HealthPresentation.Create(injury, hp, maximum, hpSegments, numeric, hiddenEnemy, exposedEnemy) is not { } health)
            return;
        _healthStrip = HealthStrip(health, _partyHealth, out _healthReadout);
        if (_partyHealth && _healthReadout is not null)
        {
            var stack = new StackPanel { IsHitTestVisible = false };
            stack.Children.Add(_healthReadout);
            stack.Children.Add(_healthStrip);
            AddHealthLayer(stack, 2);
        }
        else AddHealthLayer(_healthStrip, 2);
        FitHealthStrip(ActualWidth > 0 ? ActualWidth : DefaultWidth);
    }

    private static Grid EnemyHealthTrack(HealthPresentation health)
    {
        var track = new Grid { Height = 19, Background = Brush(WarmSurfaceDark) };
        track.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(health.Fill, GridUnitType.Star) });
        track.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1 - health.Fill, GridUnitType.Star) });
        if (health.Fill > 0)
        {
            var fill = new Border { Background = new LinearGradientBrush
            {
                StartPoint = new Point(0, 0), EndPoint = new Point(0, 1),
                GradientStops = { new GradientStop { Color = ColorFromRgb(health.Top), Offset = 0 },
                    new GradientStop { Color = ColorFromRgb(health.Bottom), Offset = 1 } }
            } };
            track.Children.Add(fill);
        }
        return track;
    }

    internal static Border HealthStrip(HealthPresentation health) =>
        HealthStrip(health, false, out _);

    private static Border HealthStrip(HealthPresentation health, bool separateLabel, out Viewbox? readout)
    {
        readout = null;
        Grid track = separateLabel ? new PartyHealthTrack(health) : EnemyHealthTrack(health);
        if (health.Label.Length != 0)
        {
            // Outline the readout for contrast against portrait art.
            // Keep every outline copy out of the accessibility tree.
            var labelLayers = new Grid { IsHitTestVisible = false };
            // Against portrait art the diagonal strokes also need a dark edge.
            (int, int)[] offsets = separateLabel
                ? [(-1, -1), (-1, 1), (1, -1), (1, 1), (-1, 0), (1, 0), (0, -1), (0, 1), (0, 0)]
                : [(-1, 0), (1, 0), (0, -1), (0, 1), (0, 0)];
            foreach (var (x, y) in offsets)
            {
                var label = Text(health.Label, 13, Brush(x == 0 && y == 0 ? 0xFFFFFFu : 0x17151Au), role: FontRole.Status, compactFont: true);
                label.TextAlignment = TextAlignment.Center;
                label.TextWrapping = TextWrapping.NoWrap;
                label.HorizontalAlignment = HorizontalAlignment.Center;
                label.FontWeight = Microsoft.UI.Text.FontWeights.SemiBold;
                label.RenderTransform = new TranslateTransform { X = x, Y = y };
                if (x != 0 || y != 0) AutomationProperties.SetAccessibilityView(label, AccessibilityView.Raw);
                labelLayers.Children.Add(label);
            }
            readout = new Viewbox
            {
                Height = 17, Margin = new Thickness(2, 0, 2, 0),
                VerticalAlignment = VerticalAlignment.Center,
                StretchDirection = StretchDirection.DownOnly, Child = labelLayers
            };
            if (!separateLabel)
            {
                SetColumnSpan(readout, 2);
                track.Children.Add(readout);
            }
        }
        var strip = new Border
        {
            IsHitTestVisible = false, Background = Brush(0x242527), Padding = new Thickness(1),
            Child = track
        };
        AutomationProperties.SetName(strip, health.AccessibleName);
        return strip;
    }

    // A scenario can turn a character's card over or remove it from the party.
    // Keep its frame and column intact, but do not expose portrait, name, or
    // status through the live card, accessibility tree, or hover caption.
    internal void SetFieldConcealment(bool reversed, bool vanished)
    {
        bool concealed = reversed || vanished;
        if (_fieldConcealed != concealed)
        {
            _fieldConcealed = concealed;
            SetHover(false);
            SetFocus(false);
            _art.Visibility = _nameBand.Visibility = _fade.Visibility =
                concealed ? Visibility.Collapsed : Visibility.Visible;
            AutomationProperties.SetName(this, concealed ? "" : _name);
        }
        if (concealed)
        {
            ShowHealth("", null, null, [], allowNumeric: false);
            if (_battleOutline is not null) SetBattleHighlights(false, false, false);
            if (_inspectionMark is not null || _inspectButton is not null) SetInspection(false);
            if (_inspectButton is not null) _inspectButton.Visibility = Visibility.Collapsed;
        }
        if (reversed && !vanished)
        {
            if (_reverseLayer is null)
            {
                // Prefer a locally supplied skin's card back. The neutral,
                // fully opaque fallback is also safe without any original assets.
                _reverseLayer = ClassicPictures.HasPicture("REVERSE")
                    ? ClassicPictures.Picture("REVERSE", CompositionStretch.Fill)
                    : new Border
                    {
                        Background = Brush(WarmFooterDark), Padding = new Thickness(5),
                        Child = new Border { BorderBrush = Brush(0xB29065),
                            BorderThickness = new Thickness(2), Background = Brush(WarmControlDark) }
                    };
                _reverseLayer.IsHitTestVisible = false;
                SetRowSpan(_reverseLayer, 3);
                Children.Add(_reverseLayer);
            }
            AutomationProperties.SetName(this, "裏向きのカード");
        }
        else if (_reverseLayer is not null)
        {
            Children.Remove(_reverseLayer);
            _reverseLayer = null;
        }
        UpdateAppearance();
        if (vanished) AutomationProperties.SetName(this, "");
        Opacity = vanished ? 0 : 1;
        IsHitTestVisible = !concealed;
        if (vanished)
        {
            _fieldNormalAccessibility ??= AutomationProperties.GetAccessibilityView(this);
            AutomationProperties.SetAccessibilityView(this, AccessibilityView.Raw);
        }
        else if (_fieldNormalAccessibility is { } normal)
        {
            AutomationProperties.SetAccessibilityView(this, normal);
            _fieldNormalAccessibility = null;
        }
    }

    internal static Grid Command(string name, string picture, Action? action, FrameworkElement? art = null, bool large = false) =>
        Command(name, picture, action, out _, art, large);

    internal static Grid Command(string name, string picture, Action? action, out Button button, FrameworkElement? art = null, bool large = false)
    {
        art ??= ClassicPictures.HasPicture(picture)
            ? ClassicPictures.Picture(picture, CompositionStretch.Uniform)
            : Icon(picture switch
            {
                "COMMAND0" or "COMMAND4" => Symbol.Play,
                "COMMAND1" => Symbol.Back,
                "COMMAND2" => Symbol.Library,
                "COMMAND3" => Symbol.Pictures,
                "COMMAND5" => Symbol.Folder,
                "COMMAND7" => Symbol.Shop,
                "COMMAND6" => Symbol.Document,
                "GUILD" => Symbol.World,
                "INFORMANT" => Symbol.Find,
                "COMMAND9" => Symbol.Pause,
                "COMMAND10" => Symbol.Remove,
                "COMMAND11" => Symbol.Save,
                _ => Symbol.Contact
            });
        var face = new CardFace(name, art, portrait: large) { _menuCommand = true };
        button = face.CreateButton();
        button.IsEnabled = action is not null;
        face.SetState(unavailable: action is null);
        if (action is not null) PadNavigation.Bind(button, action);
        return face.Frame(button);
    }

    internal Button CreateButton(bool clickable = true) => new PointerButton(clickable)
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
        Resize(frame, width, _portrait);
        _frame = frame;
        if (_accentSelection && !UseContrastTheme)
        {
            _accentSelectionMark = SelectionCorner();
            frame.Children.Add(_accentSelectionMark);
            UpdateAppearance();
        }
        AutomationProperties.SetName(element, _name);
        if (button is not null) AutomationProperties.SetAccessibilityView(_caption, AccessibilityView.Raw);
        frame.PointerEntered += (_, args) => TrackHover(args);
        frame.AddHandler(PointerMovedEvent, new PointerEventHandler((_, args) => TrackHover(args)), true);
        frame.PointerExited += (_, _) => SetHover(false);
        frame.AddHandler(PointerReleasedEvent, new PointerEventHandler((_, args) => TrackHover(args)), true);
        frame.PointerCanceled += (_, _) => SetHover(false);
        frame.Unloaded += (_, _) =>
        {
            SetHover(false);
            SetFocus(false);
            _preview = null;
        };
        if (button is not null)
        {
            button.GotFocus += (_, _) => SetFocus(button.FocusState == FocusState.Keyboard);
            button.LostFocus += (_, _) => SetFocus(false);
        }
        return frame;

        void TrackHover(PointerRoutedEventArgs args)
        {
            var preview = Preview;
            if (preview is null) return;
            var point = args.GetCurrentPoint(preview);
            var local = args.GetCurrentPoint(frame).Position;
            bool over = (args.Pointer.PointerDeviceType is PointerDeviceType.Mouse or PointerDeviceType.Pen) &&
                !point.IsInContact && new Rect(0, 0, frame.ActualWidth, frame.ActualHeight).Contains(local);
            SetHover(over, point.Position);
        }
    }

    private CardNamePreview? Preview => _preview ??= CardNamePreview.Find(this);

    internal string FullName => _name;
    internal string CaptionText => _caption.Text;
    internal Border NameBand => _nameBand;
    internal double CaptionSize { get; private set; }
    internal bool NameNeedsExpansion { get; private set; }
    internal double CaptionActionHeight { get; private set; }
    internal void ShowInlineCaption(bool visible) => _captionLayers.Opacity = visible ? 1 : 0;

    internal void SetCaptionActionHeight(double height)
    {
        if (CaptionActionHeight == height) return;
        CaptionActionHeight = height;
        _preview?.CaptionChanged(this);
    }

    internal static TextBlock Caption(string name)
    {
        var caption = Text(name, 17, role: FontRole.CardCaption);
        caption.FontWeight = Microsoft.UI.Text.FontWeights.SemiBold;
        caption.TextAlignment = TextAlignment.Center;
        caption.TextWrapping = TextWrapping.NoWrap;
        caption.TextTrimming = TextTrimming.CharacterEllipsis;
        return caption;
    }

    internal void SetHover(bool over, Point position = default)
    {
        if (_fieldConcealed) over = false;
        if (_hovered != over)
        {
            _hovered = over;
            UpdateAppearance();
        }
        if (over) Preview?.Hover(this, position);
        else _preview?.Leave(this);
    }

    internal void SetFocus(bool focused)
    {
        if (_fieldConcealed) focused = false;
        if (_focused == focused) return;
        _focused = focused;
        UpdateAppearance();
        if (focused) Preview?.Focus(this);
        else _preview?.Blur(this);
    }

    // Classic NORMAL and LARGE are the outer frames, independent of the artwork.
    internal const double HeightRatio = 110d / 80;
    internal const double CharacterHeightRatio = 130d / 95;
    internal static double HeightFor(double width, bool portrait = false) =>
        width * (portrait ? CharacterHeightRatio : HeightRatio);

    internal static void Resize(FrameworkElement frame, double width, bool portrait = false)
    {
        frame.Width = width;
        frame.Height = HeightFor(width, portrait);
    }

    internal void SetSelected(bool selected)
    {
        _selected = selected;
        UpdateAppearance();
    }

    // null: ordinary card; false: eligible but unchecked; true: checked.
    internal void SetBatchSelection(bool? selected)
    {
        if (selected is null)
        {
            if (_batchMark is null) return;
            Children.Remove(_batchMark);
            _batchMark = null;
            SetSelected(false);
            return;
        }
        SetSelected(selected.Value);
        if (_batchMark is null)
        {
            var glyph = Icon(Symbol.Accept);
            glyph.Foreground = Ivory;
            _batchMark = new Border
            {
                Width = 18, Height = 18, CornerRadius = new CornerRadius(2),
                BorderThickness = new Thickness(1),
                HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Top,
                Margin = new Thickness(2), IsHitTestVisible = false,
                Child = new Viewbox { Width = 12, Height = 12, Child = glyph }
            };
            SetRow(_batchMark, 1);
            Children.Add(_batchMark);
            AutomationProperties.SetAccessibilityView(_batchMark, AccessibilityView.Raw);
        }
        // Card stock remains light in both themes; the empty box should too.
        _batchMark.Background = selected.Value ? Seal : UncheckedBatchPaper;
        _batchMark.BorderBrush = selected.Value ? SelectedEdge : NormalEdge;
        _batchMark.Child.Visibility = selected.Value ? Visibility.Visible : Visibility.Collapsed;
    }

    internal void UseAccentSelection()
    {
        _accentSelection=true;
        UpdateAppearance();
    }

    internal void SetState(bool unavailable = false, bool selected = false, bool target = false)
    {
        _unavailable = unavailable;
        _selected = selected;
        _target = target;
        UpdateAppearance();
    }

    // Battle-only overlays have no input, no saved game state, and no effect on card size.
    // Candidate frames are still handled by SetState; only a committed target gets the arrow.
    internal void SetBattleHighlights(bool actor, bool hand, bool assignedTarget)
    {
        if (_frame is not { } frame) return;
        _battleHighlights = true;
        if (_battleOutline is null)
        {
            _battleOutline = new Border { BorderBrush = UseContrastTheme ? Brush(0xF4F1D8) : CardSelectionEdge, BorderThickness = new Thickness(2),
                Margin = new Thickness(3), IsHitTestVisible = false, Visibility = Visibility.Collapsed };
            frame.Children.Add(_battleOutline);
            _actorMarker = Marker(arrow: false);
            _assignedMarker = Marker(arrow: true);
            frame.Children.Add(_actorMarker);
            frame.Children.Add(_assignedMarker);
            _handSelectionMark = SelectionCorner();
            if (!_portrait && !UseContrastTheme)
            {
                // Scale the outside tab with the hand without covering the caption or changing the card ratio.
                void SizeMark(double width)
                {
                    _handSelectionMark.Width = Math.Clamp(width * .34, 16, 46);
                    _handSelectionMark.Height = Math.Clamp(width * .10, 6, 12);
                    _handSelectionMark.Margin = new Thickness(0, -_handSelectionMark.Height + 2, 3, 0);
                    _battleOutline.BorderThickness = new Thickness(Math.Clamp(Math.Round(width / 30), 2, 4));
                }
                SizeMark(frame.Width);
                frame.SizeChanged += (_, e) => SizeMark(e.NewSize.Width);
            }
            frame.Children.Add(_handSelectionMark);
        }
        _battleSelection = actor || hand;
        UpdateAppearance();
        _battleOutline.Visibility = actor || hand ? Visibility.Visible : Visibility.Collapsed;
        _handSelectionMark!.Visibility = hand && !UseContrastTheme ? Visibility.Visible : Visibility.Collapsed;
        _actorMarker!.Visibility = actor ? Visibility.Visible : Visibility.Collapsed;
        _assignedMarker!.Visibility = assignedTarget ? Visibility.Visible : Visibility.Collapsed;
        _actorMarker.HorizontalAlignment = actor && assignedTarget ? HorizontalAlignment.Left : HorizontalAlignment.Center;
        _assignedMarker.HorizontalAlignment = actor && assignedTarget ? HorizontalAlignment.Right : HorizontalAlignment.Center;
        if (!_portrait)
        {
            // The hand is never part of authored fighter motion; lift without changing its layout.
            frame.RenderTransform = _handLift;
            _handLift.Y = hand ? -5 : 0;
        }
    }

    private static Border SelectionCorner()
    {
        // Small tab sits on the outer frame, not on the name, art or health.
        var mark = new Border { Width=15, Height=6, Background=ActiveSelection,
            BorderBrush=Ivory, BorderThickness=new Thickness(1),
            Margin=new Thickness(0,-3,3,0), HorizontalAlignment=HorizontalAlignment.Right,
            VerticalAlignment=VerticalAlignment.Top, CornerRadius=new CornerRadius(1),
            IsHitTestVisible=false, Visibility=Visibility.Collapsed };
        AutomationProperties.SetAccessibilityView(mark,AccessibilityView.Raw);
        return mark;
    }

    private static Grid Marker(bool arrow)
    {
        double height = arrow ? 17 : 10;
        var marker = new Grid { Width = 20, Height = height,
            VerticalAlignment = VerticalAlignment.Top, HorizontalAlignment = HorizontalAlignment.Center,
            Margin = new Thickness(0, 1 - height, 0, 0), IsHitTestVisible = false, Visibility = Visibility.Collapsed };
        var points = arrow
            ? new PointCollection { new(8, 1), new(12, 1), new(12, 8), new(18, 8), new(10, 16), new(2, 8), new(8, 8) }
            : new PointCollection { new(2, 1), new(18, 1), new(10, 9) };
        marker.Children.Add(new Microsoft.UI.Xaml.Shapes.Polygon
        {
            Points = points, Fill = arrow || UseContrastTheme ? Brush(arrow ? 0xFFFFFFu : DefaultSelectionLight) : ActiveSelection, Stroke = Brush(0x181818),
            StrokeThickness = 1.3, Stretch = Stretch.None
        });
        AutomationProperties.SetAccessibilityView(marker, AccessibilityView.Raw);
        return marker;
    }

    // A disclosed enemy can be examined by mouse, keyboard, or an explicit
    // accessible magnifier button. It invokes the same read-only action as right-click.
    internal void SetInspectionAction(string id, Action action)
    {
        if (_frame is not { } frame || _inspectButton is not null) return;
        var icon = Icon(Symbol.Find);
        icon.Foreground = Ivory;
        _inspectButton = new PointerButton
        {
            Width = 22, Height = 22, MinWidth = 0, MinHeight = 0, Padding = new Thickness(0),
            Background = Brush(0x343230), BorderBrush = Brush(0xA49B8B), BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(11), Content = new Viewbox { Width = 13, Height = 13, Child = icon },
            HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Bottom,
            Margin = new Thickness(0, 0, 4, 25)
        };
        AutomationProperties.SetName(_inspectButton, "詳細を開く");
        AutomationProperties.SetAutomationId(_inspectButton, id);
        _inspectButton.Click += (_, _) => action();
        frame.Children.Add(_inspectButton);
    }

    internal void HideInspectionAction()
    {
        if (_inspectButton is not null) _inspectButton.Visibility = Visibility.Collapsed;
        if (_inspectionMark is not null) _inspectionMark.Visibility = Visibility.Collapsed;
    }

    internal void SetInspection(bool active)
    {
        if (_frame is not { } frame) return;
        if (_inspectButton is { } button)
        {
            button.Background = Brush(active ? DefaultSelectionLight : 0x343230u);
            if (button.Content is Viewbox { Child: SymbolIcon icon })
                icon.Foreground = active ? Brush(0x292721) : Ivory;
            AutomationProperties.SetItemStatus(button, active ? "詳細を表示中" : "");
            return;
        }
        if (_inspectionMark is null)
        {
            var icon = Icon(Symbol.Find);
            icon.Foreground = Brush(0x292721);
            _inspectionMark = new Border { Background = Brush(DefaultSelectionLight), BorderBrush = Brush(0x292721),
                BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(11), Width = 22, Height = 22,
                Child = new Viewbox { Width = 14, Height = 14, Child = icon }, HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Bottom,
                Margin = new Thickness(0, 0, 4, 25), IsHitTestVisible = false, Visibility = Visibility.Collapsed };
            AutomationProperties.SetName(_inspectionMark, "詳細を表示中");
            frame.Children.Add(_inspectionMark);
        }
        _inspectionMark.Visibility = active ? Visibility.Visible : Visibility.Collapsed;
    }

    private void UpdateAppearance()
    {
        BorderBrush = _fieldConcealed ? NormalEdge : _focused ? FocusEdge : _target ? TargetEdge :
            _selected ? ((_accentSelection || _battleSelection) && !UseContrastTheme ? CardSelectionEdge : SelectedEdge) : _unavailable ? DisabledCardEdge : _hovered ? HoverEdge : NormalEdge;
        _selectedOutline.BorderBrush = (_accentSelection || _battleSelection) && !UseContrastTheme ? CardSelectionEdge : DefaultSelectedOutline;
        _selectedOutline.Visibility = !_fieldConcealed && _selected ? Visibility.Visible : Visibility.Collapsed;
        _targetMark.Visibility = !_fieldConcealed && _target && (_selected || _battleHighlights && _focused) ? Visibility.Visible : Visibility.Collapsed;
        if(_accentSelectionMark is not null)
            _accentSelectionMark.Visibility = !_fieldConcealed && _selected ? Visibility.Visible : Visibility.Collapsed;
        // A menu command is visibly unavailable without adding a misleading lock.
        // Depleted cards and combat-target feedback retain their existing treatment.
        _art.Opacity = _unavailable ? (_menuCommand ? 0.30 : 0.52) : 1;
    }

    private void FitHealthStrip(double width)
    {
        if (_healthStrip?.Child is not Grid track) return;
        // The party readout sits above the gauge while the portrait still spans all rows.
        double height = Math.Clamp(width * .15, 11, 19);
        if (_healthReadout is not null) _healthReadout.Height = _partyHealth ? Math.Clamp(width * .18, 16, 24) : height - 2;
        if (track is PartyHealthTrack party)
        {
            party.Fit(width);
            double inset = Math.Clamp(Math.Round(width * .035), 2, 6);
            _healthStrip.Margin = new Thickness(inset, _healthReadout is null ? 0 : 1, inset, inset);
        }
        else track.Height = height;
    }

    private void FitCaption(double width)
    {
        if (width <= 0) return;
        FitHealthStrip(width);
        double size = UiFonts.Size(FontRole.CardCaption, Math.Clamp(width * 0.13, 10, 17));
        CaptionSize = size;
        _nameBand.Height = Math.Ceiling(size * 1.5) + 4;
        double available = Math.Max(0, width - BorderThickness.Left - BorderThickness.Right -
            _nameBand.Padding.Left - _nameBand.Padding.Right - _captionLayers.Padding.Left - _captionLayers.Padding.Right);
        double nameWidth = MeasureCaption(size);
        if (_levelLayers is not null)
        {
            // Keep the full name width on small cards, dropping the level just below it if needed.
            double levelSize = Math.Max(10, size * .82);
            foreach (TextBlock layer in _levelLayers.Children) layer.FontSize = levelSize;
            var label = (TextBlock)_levelLayers.Children.Last();
            label.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
            double besideLevel = available - label.DesiredSize.Width - 4;
            bool fits = nameWidth <= besideLevel || MeasureCaption(size * .82) <= besideLevel;
            _caption.FontSize = size;
            if (fits) available = besideLevel;
            double top = fits ? Math.Round((size - levelSize) / 2) : _nameBand.Height - 4;
            _levelLayers.Margin = new Thickness(0, top, 3, 0);
            SetCaptionActionHeight(top + label.DesiredSize.Height);
        }
        NameNeedsExpansion = nameWidth > available;
        if (NameNeedsExpansion)
        {
            double lower = size * 0.82;
            if (MeasureCaption(lower) <= available)
            {
                double upper = size;
                while (upper - lower > 0.25)
                {
                    double middle = (upper + lower) / 2;
                    if (MeasureCaption(middle) <= available) lower = middle;
                    else upper = middle;
                }
            }
            _caption.FontSize = lower;
        }
        _fade.Height = Math.Min(HeightFor(width, _portrait), _nameBand.Height * 1.7);
        foreach (TextBlock layer in _captionLayers.Children) layer.FontSize = _caption.FontSize;
        if (_art is Viewbox fallback) fallback.MaxWidth = fallback.MaxHeight = Math.Clamp(width * 0.36, 20, 48);
    }

    private double MeasureCaption(double size)
    {
        _caption.FontSize = size;
        _caption.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
        return _caption.DesiredSize.Width;
    }

    private Border? _returnLevel;
    internal void SetReturnLevel(int level)
    {
        if (_returnLevel is not null) Children.Remove(_returnLevel);
        _returnLevel = Badge($"Lv. {level}", HorizontalAlignment.Right);
        _returnLevel.VerticalAlignment = VerticalAlignment.Top;
        _returnLevel.Margin = new Thickness(2);
        _returnLevel.IsHitTestVisible = false;
        Grid.SetRow(_returnLevel, 1);
        AutomationProperties.SetName(_returnLevel, $"Lv. {level}");
        Children.Add(_returnLevel);
    }

    private static Border Badge(string value, HorizontalAlignment alignment)
    {
        var text = Text(value, 11, Ivory, role: FontRole.Status, compactFont: true);
        text.TextWrapping = TextWrapping.NoWrap;
        text.TextTrimming = TextTrimming.CharacterEllipsis;
        AutomationProperties.SetAccessibilityView(text, AccessibilityView.Raw);
        return new Border { Child = text, Background = Seal, Padding = new Thickness(3, 1, 3, 1),
            HorizontalAlignment = alignment };
    }
}
