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
    private static readonly SolidColorBrush NormalEdge = Brush(0x5C4136);
    private static readonly SolidColorBrush HoverEdge = Brush(0xCB963E);
    private static readonly SolidColorBrush FocusEdge = Brush(0x7C9BDE);
    private static readonly SolidColorBrush SelectedEdge = Brush(0xA591DD);
    private static readonly SolidColorBrush TargetEdge = Brush(0xFFD566);
    private static readonly SolidColorBrush Transparent = new(Microsoft.UI.Colors.Transparent);

    private readonly string _name;
    private readonly bool _portrait;
    private readonly TextBlock _caption;
    private readonly Border _nameBand;
    private SolidColorBrush? _injuryPaper;
    private readonly List<FrameworkElement> _healthLayers = [];
    private (string Injury, int? Hp, int? Maximum, int? Segments, bool Numeric, bool CompactInjury)? _healthView;
    private IReadOnlyList<BattleEffect> _healthEffects = [];
    private FrameworkElement? _reverseLayer;
    private bool _fieldConcealed;
    private AccessibilityView? _fieldNormalAccessibility;
    private readonly FrameworkElement _art;
    private readonly Border _targetMark;
    private bool _unavailable;
    private bool _selected;
    private bool _target;
    private bool _hovered;
    private bool _focused;
    private CardNamePreview? _preview;

    internal CardFace(string name, FrameworkElement art, bool portrait = false, string status = "", string count = "",
        CardUses uses = default, CardNameStyle? sampleStyle = null)
    {
        _name = name;
        _portrait = portrait;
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

        _caption = Caption(name.Replace("\r\n", " ").Replace('\r', ' ').Replace('\n', ' '));
        _caption.TextAlignment = TextAlignment.Left;
        _captionLayers.Children.Add(_caption);
        _nameBand = new Border
        {
            Child = _captionLayers, Padding = new Thickness(3, 0, 3, 0), IsHitTestVisible = false
        };
        _targetMark = new Border { BorderBrush = TargetEdge, BorderThickness = new Thickness(0, 2, 0, 0),
            IsHitTestVisible = false, Visibility = Visibility.Collapsed };

        _art = art is SymbolIcon icon ? new Viewbox { Child = icon } : art;
        _art.IsHitTestVisible = false;
        _art.Margin = new Thickness(_art is ScenarioArtViewport ? -2 : portrait ? 0 : 4);
        SetRowSpan(_art, 3);
        Children.Add(_art);
        SetRowSpan(_fade, 3);
        Children.Add(_fade);
        Children.Add(_nameBand);
        Children.Add(_targetMark);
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
                if (uses.Kind == "skill")
                {
                    for (DependencyObject? parent = VisualTreeHelper.GetParent(this); parent is not null;
                        parent = VisualTreeHelper.GetParent(parent))
                    {
                        if (parent is not Button button) continue;
                        AutomationProperties.SetItemStatus(button, status.Length != 0 ? status : uses.Description);
                        break;
                    }
                }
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
        bool allowNumeric = true, int? hpSegments = null, bool compactInjury = false)
    {
        // Use the same card decoration for exploration and battle. The field
        // reuses its card faces between replies, so old layers must not accumulate.
        bool numeric = allowNumeric && NumericDisplay.ShowNumbers;
        var view = (injury, hp, maximum, hpSegments, numeric, compactInjury);
        if (_healthView == view && _healthEffects.SequenceEqual(effects)) return;
        foreach (var layer in _healthLayers) Children.Remove(layer);
        _healthLayers.Clear();
        _healthView = view;
        _healthEffects = effects.ToArray();

        void AddHealthLayer(FrameworkElement layer, int row)
        {
            SetRow(layer, row);
            Children.Add(layer);
            _healthLayers.Add(layer);
        }
        // 顔画像が背景を覆っても、名前欄と状態名で判別できるようにする。
        _injuryPaper = injury switch
        {
            "負傷" => InjuryPaper,
            "重傷" => DangerPaper,
            "意識不明" => FaintPaper,
            _ => null
        };
        // In battle, a conscious fighter's injury color belongs to the
        // name band, not the artwork. Keep the unmistakable fainted tint.
        bool narrowMarker = compactInjury && injury != "意識不明";
        Background = narrowMarker ? CardPaper : _injuryPaper ?? CardPaper;
        UpdateAppearance();
        if (narrowMarker && _injuryPaper is not null)
        {
            var marker = new Border { Background = _injuryPaper, Height = 4,
                VerticalAlignment = VerticalAlignment.Bottom, IsHitTestVisible = false };
            AutomationProperties.SetName(marker, injury);
            AddHealthLayer(marker, 0);
        }
        // 不透明な顔画像にも状態色を重ね、状態アイコンはその上に描く。
        else if (_injuryPaper is not null)
        {
            var tint = new Border
            {
                Background = _injuryPaper, IsHitTestVisible = false,
                Opacity = injury switch { "意識不明" => 0.48, "重傷" => 0.26, _ => 0.20 }
            };
            AddHealthLayer(tint, 1);
            if (injury == "意識不明")
            {
                var shade = new Border { Background = Brush(0x000000), Opacity = 0.28, IsHitTestVisible = false };
                AddHealthLayer(shade, 1);
            }
        }

        if (effects.Count > 0)
        {
            var icons = BattleEffect.Row(effects);
            AddHealthLayer(icons, 1);
        }

        bool exact = hp is >= 0 && maximum is > 0;
        if (!exact && hpSegments is null) return;
        if (numeric && exact)
        {
            // Keep the numbers inside the same single-row gauge so the portrait
            // stays visible. A darker fill maintains contrast with the light text.
            var numericTrack = new Grid { Height = 15, Background = Brush(0x59464A) };
            double ratio = Math.Clamp((double)hp!.Value / maximum!.Value, 0, 1);
            numericTrack.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(ratio, GridUnitType.Star) });
            numericTrack.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1 - ratio, GridUnitType.Star) });
            if (ratio > 0) numericTrack.Children.Add(new Border { Background = Brush(0xA84237) });
            var label = Text($"{hp}/{maximum}", 13, Ivory, role: FontRole.Status);
            label.TextAlignment = TextAlignment.Center;
            label.TextWrapping = TextWrapping.NoWrap;
            label.FontWeight = Microsoft.UI.Text.FontWeights.SemiBold;
            var readout = new Viewbox
            {
                Height = 14, Margin = new Thickness(2, 0, 2, 0),
                VerticalAlignment = VerticalAlignment.Center,
                StretchDirection = StretchDirection.DownOnly, Child = label
            };
            SetColumnSpan(readout, 2);
            numericTrack.Children.Add(readout);
            var numericStrip = new Border
            {
                Background = Brush(0x30262A), Padding = new Thickness(0, 1, 0, 1), IsHitTestVisible = false,
                Child = new Border { Child = numericTrack, BorderBrush = Brush(0xB29065), BorderThickness = new Thickness(0, 1, 0, 1) }
            };
            AutomationProperties.SetName(numericStrip, $"HP {hp}/{maximum}");
            AddHealthLayer(numericStrip, 2);
            return;
        }
        // REIWA intentionally shows only whole pips, not Py's exact pixel fill.
        // Round up so every conscious fighter has at least one visible pip.
        const int segmentCount = 5;
        int filled = hpSegments is int segments ? Math.Clamp(segments, 0, segmentCount)
            : (int)(((long)Math.Min(hp!.Value, maximum!.Value) * segmentCount + maximum.Value - 1) / maximum.Value);
        var track = new Grid { Background = Brush(0x59464A), Height = 6 };
        for (int i = 0; i < segmentCount; i++)
            track.ColumnDefinitions.Add(new ColumnDefinition());
        if (filled > 0)
        {
            var fill = new Border { Background = Brush(0xCE5445) };
            SetColumnSpan(fill, filled);
            track.Children.Add(fill);
        }
        for (int i = 1; i < segmentCount; i++)
        {
            var divider = new Border { Width = 1, Background = Ink, HorizontalAlignment = HorizontalAlignment.Left };
            SetColumn(divider, i);
            track.Children.Add(divider);
        }
        var strip = new Border
        {
            IsHitTestVisible = false, Background = Brush(0x30262A), Padding = new Thickness(0, 4, 0, 4),
            Child = new Border { Child = track, BorderBrush = Brush(0xB29065), BorderThickness = new Thickness(0, 1, 0, 1) }
        };
        AutomationProperties.SetName(strip, $"HP {filled}/5 段階");
        AddHealthLayer(strip, 2);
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
        if (concealed) ShowHealth("", null, null, [], allowNumeric: false);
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
                        Background = Brush(0x453541), Padding = new Thickness(5),
                        Child = new Border { BorderBrush = Brush(0xB29065),
                            BorderThickness = new Thickness(2), Background = Brush(0x564350) }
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
                "COMMAND9" => Symbol.Pause,
                "COMMAND10" => Symbol.Remove,
                "COMMAND11" => Symbol.Save,
                _ => Symbol.Contact
            });
        var face = new CardFace(name, art, portrait: large);
        button = face.CreateButton();
        button.IsEnabled = action is not null;
        face.SetState(unavailable: action is null);
        if (action is not null) button.Click += (_, _) => action();
        return face.Frame(button);
    }

    internal Button CreateButton() => new PointerButton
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
        _art.Opacity = _unavailable ? 0.52 : 1;
    }

    private void FitCaption(double width)
    {
        if (width <= 0) return;
        double size = UiFonts.Size(FontRole.CardCaption, Math.Clamp(width * 0.13, 10, 17));
        CaptionSize = size;
        _nameBand.Height = Math.Ceiling(size * 1.5) + 4;
        double available = Math.Max(0, width - BorderThickness.Left - BorderThickness.Right -
            _nameBand.Padding.Left - _nameBand.Padding.Right - _captionLayers.Padding.Left - _captionLayers.Padding.Right);
        NameNeedsExpansion = MeasureCaption(size) > available;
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

    private static Border Badge(string value, HorizontalAlignment alignment)
    {
        var text = Text(value, 11, Ivory, role: FontRole.Status);
        text.TextWrapping = TextWrapping.NoWrap;
        text.TextTrimming = TextTrimming.CharacterEllipsis;
        AutomationProperties.SetAccessibilityView(text, AccessibilityView.Raw);
        return new Border { Child = text, Background = Seal, Padding = new Thickness(3, 1, 3, 1),
            HorizontalAlignment = alignment };
    }
}
