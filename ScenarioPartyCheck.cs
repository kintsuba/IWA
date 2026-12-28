using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Automation.Peers;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Animation;
using static IWA.LedgerTheme;

namespace IWA;

/// <summary>Read-only party snapshot alongside the scenario board.</summary>
internal sealed class ScenarioPartyCheck : Grid
{
    private const double CardGap = 7;
    private readonly InspectorPerson[] _people;
    private readonly List<(CardFace Face, Grid Frame, Button Button, StackPanel Tile)> _cards = [];
    private readonly StackPanel _strip = new() { Orientation = Orientation.Horizontal, Spacing = CardGap, Padding = new Thickness(3, 2, 3, 4) };
    private readonly ScrollViewer _cardsScroll;
    private readonly ScrollViewer _detailsScroll;
    private readonly TextBlock _identity = Text("", 14, Ink, role: FontRole.Body);
    private readonly TextBlock _traits = Text("", 14, Ink, role: FontRole.Body);
    private readonly Border _sheet;
    private readonly TranslateTransform _slide = new();
    private readonly Grid _content;
    private Storyboard? _motion;
    private double _cardWidth = 70;
    private readonly double _minimumDetailsHeight;
    private double _heightLimit;
    private bool _stacked, _heightCheckQueued;
    private int _selected;
    internal bool HasMembers => _people.Length > 0;
    internal bool IsOpen { get; private set; }
    private readonly BoardPadPrompt _dismissPrompt;
    internal void SetPadProfile(PadButtonProfile? profile) => _dismissPrompt.SetProfile(profile);
    internal void FocusSelectedForPad()
    {
        if (IsOpen && _cards.Count != 0)
            PadNavigation.Focus(_cards[Math.Clamp(_selected, 0, _cards.Count - 1)].Button);
    }
    internal void ScrollDetails(int delta) => PadNavigation.Scroll(_detailsScroll, delta);

    internal ScenarioPartyCheck(InnView inn, Action close)
    {
        Visibility = Visibility.Collapsed;
        _people = inn.Members.Select((name, slot) => inn.InspectorMembers?.ElementAtOrDefault(slot) ??
            InspectorData.ReadPerson(null, name, inn.MemberPortraits.ElementAtOrDefault(slot))).ToArray();
        AutomationProperties.SetAutomationId(this, "ScenarioPartyCheck");
        AutomationProperties.SetName(this, "現在のパーティー");

        var title = Text($"現在のパーティー（{_people.Length}人）", 16, Ink, role: FontRole.Heading);
        var dismiss = DismissIconButton(close, label: "パーティー確認を閉じる");
        AutomationProperties.SetAutomationId(dismiss, "ScenarioPartyCheckClose");
        _dismissPrompt = new BoardPadPrompt(dismiss, PadAction.Back);
        var header = new Grid { ColumnSpacing = 5 };
        header.ColumnDefinitions.Add(new());
        header.ColumnDefinitions.Add(new() { Width = GridLength.Auto });
        header.Children.Add(title);
        header.Children.Add(dismiss);
        SetColumn(dismiss, 1);

        _cardsScroll = new ScrollViewer
        {
            Content = _strip, HorizontalScrollBarVisibility = ScrollBarVisibility.Auto,
            VerticalScrollMode = ScrollMode.Disabled, VerticalScrollBarVisibility = ScrollBarVisibility.Disabled,
            HorizontalScrollMode = ScrollMode.Enabled, HorizontalContentAlignment = HorizontalAlignment.Left,
            VerticalContentAlignment = VerticalAlignment.Top, ZoomMode = ZoomMode.Disabled
        };
        AutomationProperties.SetAutomationId(_cardsScroll, "ScenarioPartyCards");
        AutomationProperties.SetName(_cardsScroll, "パーティーの冒険者一覧");
        _cardsScroll.SizeChanged += (_, _) => RevealSelection();
        foreach (var (person, slot) in _people.Select((p, i) => (p, i)))
        {
            var face = new CardFace(person.Name, RegistrationScreen.PortraitPicture(person.Portrait, Stretch.UniformToFill), portrait: true);
            var button = face.CreateButton();
            var frame = face.Frame(button, _cardWidth);
            string level = person.Level is int l ? $"Lv. {l}" : "Lv. 不明";
            var caption = Text(level, 13, Ink, role: FontRole.CardCaption);
            caption.TextAlignment = TextAlignment.Center;
            caption.TextWrapping = TextWrapping.NoWrap;
            caption.TextTrimming = TextTrimming.CharacterEllipsis;
            AutomationProperties.SetAccessibilityView(caption, AccessibilityView.Raw);
            var tile = new StackPanel { Width = _cardWidth, Spacing = 1, Children = { frame, caption } };
            AutomationProperties.SetAutomationId(button, $"ScenarioPartyMember{slot}");
            AutomationProperties.SetName(button, $"{person.Name}　{level}");
            PadNavigation.Bind(button, () => Select(slot));
            button.GotFocus += (_, _) => { if (button.FocusState == FocusState.Keyboard) Select(slot); };
            _strip.Children.Add(tile);
            _cards.Add((face, frame, button, tile));
        }
        _identity.TextWrapping = _traits.TextWrapping = TextWrapping.Wrap;
        AutomationProperties.SetAutomationId(_identity, "ScenarioPartyIdentity");
        AutomationProperties.SetAutomationId(_traits, "ScenarioPartyTraits");
        AutomationProperties.SetLiveSetting(_identity, AutomationLiveSetting.Polite);
        var details = new StackPanel { Spacing = 2, Padding = new Thickness(1, 2, 5, 3), Children = { _identity, _traits } };
        // Measure the actual configured typeface, rather than estimating from
        // FontSize. Reserve a single line of identity and a single line of
        // traits, including the detail stack's spacing and padding.
        var sample = Text("誠実 Ag", 14, Ink, role: FontRole.Body);
        sample.Measure(new Windows.Foundation.Size(double.PositiveInfinity, double.PositiveInfinity));
        _minimumDetailsHeight = Math.Ceiling(sample.DesiredSize.Height * 2 + details.Spacing + details.Padding.Top + details.Padding.Bottom) + 1;
        _detailsScroll = new ScrollViewer
        {
            Content = details, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, VerticalScrollMode = ScrollMode.Enabled,
            HorizontalScrollMode = ScrollMode.Disabled, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
            HorizontalContentAlignment = HorizontalAlignment.Stretch, VerticalContentAlignment = VerticalAlignment.Top
        };
        AutomationProperties.SetAutomationId(_detailsScroll, "ScenarioPartyDetails");
        AutomationProperties.SetName(_detailsScroll, "選択した冒険者の情報");
        _detailsScroll.SizeChanged += (_, _) => QueueDetailsHeightCheck();
        _content = new Grid { RowSpacing = 3, ColumnSpacing = 8 };
        _content.ColumnDefinitions.Add(new ColumnDefinition());
        _content.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(0) });
        SetColumnSpan(header, 2);
        SetColumnSpan(_cardsScroll, 2);
        SetColumnSpan(_detailsScroll, 2);
        _content.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        _content.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        _content.RowDefinitions.Add(new RowDefinition());
        _content.Children.Add(header);
        _content.Children.Add(_cardsScroll);
        SetRow(_cardsScroll, 1);
        _content.Children.Add(_detailsScroll);
        SetRow(_detailsScroll, 2);
        _sheet = new Border
        {
            Background = PlainSurface, BorderBrush = Edge, BorderThickness = new Thickness(0, 1, 0, 0),
            Padding = new Thickness(12, 3, 10, 6), Child = _content, RenderTransform = _slide
        };
        Children.Add(_sheet);
        SizeChanged += (_, args) => Clip = new RectangleGeometry { Rect = new Windows.Foundation.Rect(0, 0, args.NewSize.Width, args.NewSize.Height) };
        Unloaded += (_, _) =>
        {
            _motion?.Stop();
            _motion = null;
            SettleVisibility();
        };
        if (HasMembers) Select(0);
    }

    internal void Fit(double availableHeight, bool compact, bool singlePane)
    {
        if (availableHeight <= 0) return;
        // Leave the existing work list/reader accessible even in a short window.
        // Shrink the portrait row only as needed by the vertical budget; overflow
        // horizontally instead of compressing six cards to fit the pane width.
        double max = compact ? 234 : 255;
        // At narrow widths the entire existing board shares its height with
        // the drawer: leave room for the reader's tabs, padding and body.
        double boardReserve = singlePane ? 260 : compact ? 225 : 112;
        double height = Math.Min(max, Math.Min(availableHeight * (compact ? .47 : .58), Math.Max(0, availableHeight - boardReserve)));
        // The minimum window size still needs a usable portrait row; never
        // allocate a negative height if the window is mid-resize.
        height = Math.Min(availableHeight, Math.Max(Math.Min(availableHeight * .43, 165), height));
        Height = Math.Max(0, height);
        double header = Math.Max(IconSize, UiFonts.Size(FontRole.Heading, 16) * 1.4);
        double caption = UiFonts.Size(FontRole.CardCaption, 13) * 1.5;
        double detail = UiFonts.Size(FontRole.Body, 14) * 2.5;
        // For the short, enlarged-text case there is not enough vertical room
        // for both a readable portrait strip and a two-line detail underneath.
        // Use the otherwise empty horizontal space beside the strip, without
        // changing the board behind the drawer or shrinking portraits to icons.
        bool sideBySide = compact && (height < 195 || (UiFonts.Size(FontRole.Body, 14) > 17 && height < 246));
        _stacked = !sideBySide;
        // Allow a small extra height only for the measured shortfall. Keep the
        // original card dimensions and never grow further for wrapped traits.
        _heightLimit = Math.Max(height, Math.Min(availableHeight - 100, height + _minimumDetailsHeight));
        _content.ColumnDefinitions[0].Width = new GridLength(1, GridUnitType.Star);
        _content.ColumnDefinitions[1].Width = sideBySide ? new GridLength(1, GridUnitType.Star) : new GridLength(0);
        _content.RowDefinitions[1].Height = sideBySide ? new GridLength(1, GridUnitType.Star) : GridLength.Auto;
        _content.RowDefinitions[2].Height = sideBySide ? new GridLength(0) : new GridLength(1, GridUnitType.Star);
        SetColumnSpan(_cardsScroll, sideBySide ? 1 : 2);
        SetRow(_detailsScroll, sideBySide ? 1 : 2);
        SetColumn(_detailsScroll, sideBySide ? 1 : 0);
        SetColumnSpan(_detailsScroll, sideBySide ? 1 : 2);
        double preferred = compact ? 90 : 72;
        // Header, level caption, horizontal scrollbar, and (in the stacked
        // arrangement) a two-line detail area underneath the cards.
        double room = (height - header - caption - (sideBySide ? 0 : detail) - 25) / CardFace.CharacterHeightRatio;
        double width = Math.Clamp(Math.Floor(room), 48, preferred);
        if (Math.Abs(width - _cardWidth) >= .5)
        {
            _cardWidth = width;
            foreach (var card in _cards)
            {
                card.Tile.Width = width;
                CardFace.Resize(card.Frame, width, portrait: true);
            }
        }
        // Keep the strip bounded; a very small window may need to scroll the details.
        _cardsScroll.MaxHeight = sideBySide ? double.PositiveInfinity : CardFace.HeightFor(_cardWidth, portrait: true) + caption + 19;
        if (IsOpen)
        {
            DispatcherQueue.TryEnqueue(RevealSelection);
            QueueDetailsHeightCheck();
        }
    }

    private void QueueDetailsHeightCheck()
    {
        if (!_stacked || !IsOpen || _heightCheckQueued) return;
        _heightCheckQueued = DispatcherQueue.TryEnqueue(() =>
        {
            _heightCheckQueued = false;
            if (!_stacked || !IsOpen || ActualHeight <= 0) return;
            var missing = _minimumDetailsHeight - _detailsScroll.ActualHeight;
            if (missing <= .5) return;
            var required = Math.Min(_heightLimit, Height + Math.Ceiling(missing));
            if (required > Height + .5) Height = required;
        });
    }

    internal void SetOpen(bool show)
    {
        if (IsOpen == show || show && !HasMembers) return;
        double hiddenOffset = double.IsFinite(Height) ? Math.Min(Height, 48) : 48;
        bool wasDisplayed = Visibility == Visibility.Visible;
        // Capture the current visual state before stopping an animation. Rapid
        // presses can reverse an in-progress close without a flash or stale callback.
        double fromOffset = wasDisplayed ? _slide.Y : hiddenOffset;
        double fromOpacity = wasDisplayed ? _sheet.Opacity : 0;
        _motion?.Stop();
        _motion = null;
        IsOpen = show;
        _sheet.IsHitTestVisible = show;
        if (!CardMotion.Enabled)
            SettleVisibility();
        else
        {
            // Retain the drawer's layout slot while it slides out. Reclaim
            // the space only after the matching reverse animation completes.
            Visibility = Visibility.Visible;
            var motion = CardMotion.SlideParty(_sheet, _slide, fromOffset, fromOpacity, show, hiddenOffset);
            _motion = motion;
            motion.Completed += (_, _) =>
            {
                if (!ReferenceEquals(_motion, motion)) return;
                _motion = null;
                SettleVisibility();
            };
            motion.Begin();
        }
        if (show)
        {
            DispatcherQueue.TryEnqueue(() =>
            {
                if (!IsOpen) return;
                // On first open the collapsed drawer has not arranged its card buttons yet.
                UpdateLayout();
                _cards[_selected].Button.Focus(FocusState.Programmatic);
                RevealSelection();
            });
            QueueDetailsHeightCheck();
        }
    }

    private void SettleVisibility()
    {
        Visibility = IsOpen ? Visibility.Visible : Visibility.Collapsed;
        _slide.Y = 0;
        _sheet.Opacity = 1;
        _sheet.IsHitTestVisible = IsOpen;
    }

    private void Select(int slot)
    {
        if (slot < 0 || slot >= _people.Length) return;
        _selected = slot;
        for (int i = 0; i < _cards.Count; i++)
        {
            _cards[i].Face.SetSelected(i == slot);
            AutomationProperties.SetItemStatus(_cards[i].Button, i == slot ? "選択中" : "未選択");
        }
        var person = _people[slot];
        string level = person.Level is int l ? $"Lv. {l}" : "Lv. 不明";
        _identity.Text = $"{person.Name}（{slot + 1}/{_people.Length}）　{level}" +
            (string.IsNullOrWhiteSpace(person.Traits) ? "" : $"　{person.Traits}");
        _traits.Text = string.IsNullOrWhiteSpace(person.Notes) ? "特性の情報なし" : person.Notes;
        _detailsScroll.ChangeView(null, 0, null, disableAnimation: true);
        RevealSelection();
    }

    internal void RevealSelection()
    {
        if (!IsOpen || _cardsScroll.ViewportWidth <= 0 || !HasMembers) return;
        double left = 3 + _selected * (_cardWidth + CardGap);
        double right = left + _cardWidth + 3;
        double current = _cardsScroll.HorizontalOffset;
        double desired = left < current ? left - 3 : right > current + _cardsScroll.ViewportWidth ? right - _cardsScroll.ViewportWidth : current;
        desired = Math.Clamp(desired, 0, _cardsScroll.ScrollableWidth);
        if (Math.Abs(current - desired) > .5) _cardsScroll.ChangeView(desired, null, null, disableAnimation: true);
    }
}
