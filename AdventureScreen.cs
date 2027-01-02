using CommunityToolkit.WinUI;
using System.Runtime.InteropServices.WindowsRuntime;
using System.Text.Json.Nodes;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Automation.Peers;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Animation;
using Microsoft.UI.Xaml.Media.Imaging;
using Windows.Graphics.Imaging;
using Microsoft.UI.Input;
using Windows.System;
using CoreVirtualKeyStates = Windows.UI.Core.CoreVirtualKeyStates;
using static IWA.LedgerTheme;

namespace IWA;

internal sealed partial class AdventureScreen : Grid
{
    private const double SceneWidth = 632;
    private const double SceneHeight = 420;
    private const double CardGap = 14;
    private const double CardInset = CoverMargin + CoverContentInset + PageContentInset;
    private readonly EngineConnection _engine;
    private readonly InnView _inn;
    private readonly string _scenarioName;
    private readonly bool _next;
    private readonly bool _wsn;
    private bool _wsnDialogueScenery;
    private readonly Func<bool, Task> _returnToInn;
    private readonly bool _skinSystem;
    private bool _skinDeparture;
    private bool _skinBackground;
    private readonly Func<JsonObject, Task>? _returnFromSkinCommand;
    private JsonObject? _skinCommand;
    private readonly string _scenarioMaterialIdentity;
    private readonly bool _packedScenario;
    private readonly string _assetDirectory;
    private readonly CancellationTokenSource _lifetime = new();
    private readonly GameAudio _audio;
    private readonly Func<ClientSettings> _settings;
    private readonly Border _footer;
    private readonly AdventureLog _log = new();
    private readonly HashSet<string> _reportedBackground = new(StringComparer.OrdinalIgnoreCase);
    private readonly Canvas _background = new() { Width = SceneWidth, Height = SceneHeight };
    private readonly Canvas _foreground = new() { Width = SceneWidth, Height = SceneHeight, IsHitTestVisible = false };
    private readonly PartyRow _party;
    private readonly TranslateTransform _partyMotionOffset = new();
    private Storyboard? _partyMotion;
    private bool _partyVisible;
    private readonly BattlePanel _battle;
    // Py's 632 x 420 scene places the 470 x 180 message at (81, 50).
    private const double DialogueWidth = DialogueLines.WindowWidth, DialogueHeight = 180, DialogueTop = 50;
    private readonly StackPanel _dialog = new() { VerticalAlignment = VerticalAlignment.Top,
        HorizontalAlignment = HorizontalAlignment.Center };
    private readonly TextBlock _message = Text("", 20, Ivory, role: FontRole.Dialog);
    private readonly RichTextBlock _glyphMessage = new()
    {
        Foreground = Ivory, FontSize = UiFonts.Size(FontRole.Dialog, 20),
        TextWrapping = TextWrapping.Wrap, Visibility = Visibility.Collapsed
    };
    private readonly Grid _messageBody = new() { MinHeight = DialogueHeight };
    private readonly Image _speakerPortrait = new()
    {
        Width = 74, Height = 94, Stretch = Stretch.Uniform, VerticalAlignment = VerticalAlignment.Center,
        HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(15, 0, 0, 0),
        Visibility = Visibility.Collapsed, IsHitTestVisible = false
    };
    private readonly ScrollViewer _messageScroll = new()
    {
        VerticalScrollBarVisibility = ScrollBarVisibility.Auto, HorizontalScrollMode = ScrollMode.Disabled,
        HorizontalContentAlignment = HorizontalAlignment.Stretch
    };
    private readonly SolidColorBrush _dialogueBackground = new(Windows.UI.Color.FromArgb(234, 49, 43, 39));
    private readonly SolidColorBrush _dialogPanelBackground = new(Windows.UI.Color.FromArgb(245, 34, 30, 27));
    private readonly SolidColorBrush _dialogPanelOutline = new(Windows.UI.Color.FromArgb(160, 174, 148, 102));
    private readonly SolidColorBrush _dialogPanelDivider = new(Windows.UI.Color.FromArgb(110, 174, 148, 102));
    private readonly SolidColorBrush _legacyDialogueOutline = Brush(0xB39063);
    private readonly Border _dialogueBorder = new()
    {
        BorderBrush = Brush(0xB39063), BorderThickness = new Thickness(1, 1, 1, 2),
        IsHitTestVisible = false
    };
    private readonly AdventureChoicePanel _choices = new();
    private readonly Grid _choiceHost = new();
    private readonly ScrollViewer _choiceScroll = new()
    {
        VerticalScrollBarVisibility = ScrollBarVisibility.Auto, HorizontalScrollMode = ScrollMode.Disabled,
        HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled, HorizontalContentAlignment = HorizontalAlignment.Stretch,
        UseSystemFocusVisuals = false
    };
    private const double TableGap = 5;
    private readonly StackPanel _areaRows = new() { Spacing = TableGap };
    private HashSet<(int Id, string Label, string? ImagePath)> _visibleAreaCards = [];
    private readonly Canvas _positionedCards = CardPlane();
    private readonly Canvas _frontCards = CardPlane();
    private readonly Canvas _frontHost = new() { Visibility = Visibility.Collapsed };
    private readonly List<Viewbox> _positionedTiles = [];
    private readonly List<(Canvas Plane, FrameworkElement Cell)> _layeredCells = [];
    private readonly List<(Canvas Plane, Viewbox Tile)> _layeredPlaybackTiles = [];
    private bool HasPositionedCards => _positionedTiles.Count > 0;
    private bool HasLayeredCells => _layeredCells.Count > 0;
    private static Canvas CardPlane() => new()
    {
        Width = SceneWidth, Height = SceneHeight,
        Clip = new RectangleGeometry { Rect = new Windows.Foundation.Rect(0, 0, SceneWidth, SceneHeight) }
    };
    private readonly Canvas _positionedHost = new() { Visibility = Visibility.Collapsed };
    private readonly CompositeTransform _scenePosition = new();
    private readonly ScrollViewer _area;
    private readonly Grid _scene = new() { Background = new SolidColorBrush(Windows.UI.Color.FromArgb(0, 0, 0, 0)) };
    private readonly Border _campShade = new()
    {
        Background = new SolidColorBrush(Windows.UI.Color.FromArgb(112, 49, 43, 39)),
        IsHitTestVisible = false, Visibility = Visibility.Collapsed
    };
    private readonly Grid _campCards = new() { ColumnSpacing = CardGap, Visibility = Visibility.Collapsed };
    private readonly Grid _panel = new() { Visibility = Visibility.Collapsed };
    private readonly ToggleButton _camp = StatusBar.ModeButton("キャンプ");
    private readonly ToggleButton _table = StatusBar.ModeButton("テーブル");
    private readonly StackPanel _areaModes = new() { Orientation = Orientation.Horizontal, Spacing = 8,
        Visibility = Visibility.Collapsed };
    private readonly TextBlock _money = StatusBar.BalanceValue("AdventurePartyMoney");
    private readonly Border _sharedBalance;
    private readonly Button _leave = Button("宿へ戻る", ButtonRole.Subtle);
    private Task _pending = Task.CompletedTask;
    private Task? _closing;
    private Action? _advanceMessage;
    private Action? _autoAdvanceMessage;
    private bool _messageChoice;
    private double _messageScrollTarget;
    private bool _captureSpace;
    private bool _active = true;
    private bool _overlayOpen;
    private readonly DispatcherTimer _holdCtrl = new() { Interval = TimeSpan.FromMilliseconds(145) };
    private bool _controlTapPending;
    private bool _busy;
    private bool _disconnected;
    private bool _inArea;
    private bool _dialogueOverPositionedCards;
    private bool? _sceneFrameRequired;
    private double _sceneViewportHeight;
    private readonly Canvas _viewport = new() { Background = new SolidColorBrush(Windows.UI.Color.FromArgb(0, 0, 0, 0)) };
    private bool _temporaryClassicLayout;
    // All exploration scenes use the authored 632x420 coordinate system.
    // Only battles use the dedicated responsive field and hand layout.
    private bool SharedTable => _inspectView?["battle"] is not JsonObject;
    private bool ClassicLayout => _temporaryClassicLayout && _inspectView?["battle"] is not JsonObject;
    private bool _campAllowed;
    private bool _camping;
    private bool _canSave;
    private bool _canAcceptDefeat;
    private string _leaveLabel = "宿へ戻る";
    private readonly MenuFlyoutItem _abortAdventure = new()
    {
        FontFamily = UiFonts.For(FontRole.MenuItem), Text = "冒険を中止…", Visibility = Visibility.Collapsed
    };
    private bool _hasSavedAdventure;
    private bool _backpackAllowed;
    private bool _useWsnMessageLayout;
    private AdventureMessage? _displayedMessage;
    private bool _temporaryMonospace;
    private bool _hasAuthoredBackgroundContent;
    private Windows.UI.Color? _uniformEffectBackground;
    private readonly SolidColorBrush _adventureBackdropBrush = Brush(0x141615);

    internal AdventureScreen(ScenarioView work, InnView inn, EngineConnection engine, JsonNode arrival,
        GameAudio audio, Action toggleFullScreen, Func<Task> showSettings, Func<ClientSettings> getSettings,
        Action<bool> saveBattleRoundPreference, Func<bool, Task> returnToInn, Window window, bool resumed,
        Func<JsonObject, Task>? returnFromSkinCommand = null, Action<double,double>? saveTrialToolbarPosition = null)
    {
        _engine = engine;
        _inn = inn;
        _scenarioName = work.Name;
        _traceWork = work;
        _hasSavedAdventure = inn.HasCheckpoint;
        _next = work.Format == "NEXT";
        _wsn = work.Format == "WSN";
        _returnToInn = returnToInn;
        _skinSystem = arrival["skin_system"]?.GetValue<bool>() == true;
        _skinDeparture = arrival["skin_departure"]?.GetValue<bool>() == true;
        _returnFromSkinCommand = returnFromSkinCommand;
        if (_skinSystem && returnFromSkinCommand is null) throw new ArgumentException("Skin system requires a client command handler.");
        _scenarioMaterialIdentity = work.Identity + (work.ArchiveRevision is { } revision ? "\0" + revision : "");
        _packedScenario = work.IsArchive || work.IsPackedWsn;
        _assetDirectory = Path.GetDirectoryName(work.Path)!;
        _audio = audio;
        _settings = getSettings;
        _temporaryClassicLayout = _skinSystem || getSettings().DefaultClassicLayout;
        Background = _adventureBackdropBrush;
        RowDefinitions.Add(new RowDefinition());
        RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        void AddLayers(Grid parent, FrameworkElement layers, int rows)
        {
            layers.HorizontalAlignment = HorizontalAlignment.Left;
            layers.VerticalAlignment = VerticalAlignment.Top;
            layers.IsHitTestVisible = false;
            // The host measures to the viewport even when the logical canvas is wider.
            var host = new Canvas { IsHitTestVisible = false };
            host.Children.Add(layers);
            Grid.SetRowSpan(host, rows);
            parent.Children.Add(host);
        }
        AddLayers(this, _background, RowDefinitions.Count);
        // Table portraits open the owner's cards. During single-choice
        // dialogue the same gesture still advances the message.
        _party = new PartyRow(inn, openMember: OnFieldMember, inspectMember: OpenMemberInspector)
        {
            RenderTransform = _partyMotionOffset
        };
        Grid.SetRow(_party, 1);
        Children.Add(_campShade);
        _scene.RowDefinitions.Add(new RowDefinition());
        _scene.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        _viewport.Children.Add(_scene);
        Children.Add(_viewport);
        _viewport.SizeChanged += (_, _) => ResizeScene();

        _area = new ScrollViewer
        {
            Content = _areaRows, Visibility = Visibility.Collapsed,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
            HorizontalContentAlignment = HorizontalAlignment.Stretch
        };
        AutomationProperties.SetName(_area, "施設と行き先");
        _scene.Children.Add(_area);
        _positionedCards.RenderTransform = _scenePosition;
        _positionedHost.Children.Add(_positionedCards);
        _scene.Children.Add(_positionedHost);
        _campCards.MaxWidth = 4 * CardFace.DefaultWidth + 3 * CardGap;
        _campCards.VerticalAlignment = VerticalAlignment.Top;
        _scene.Children.Add(_campCards);
        _battle = new BattlePanel(inn, request => RunInput(request),
            getSettings().BattleRoundCollapsed, saveBattleRoundPreference)
        {
            InspectMember = OpenMemberInspector
        };
        Grid.SetRowSpan(_battle, 2);
        _battle.OpenBattleLog = ShowLogAsync;
        _scene.Children.Add(_battle);
        _battle.AuthoredLayoutChanged += () => FitSceneLayers(_scene.ActualWidth, _sceneViewportHeight);
        _menuPlaybackCards.RenderTransform = _scenePosition;
        _menuPlaybackHost.Children.Add(_menuPlaybackCards);
        _scene.Children.Add(_menuPlaybackHost);
        // WinUI hit-tests siblings in reverse paint order. Keep the party between both planes.
        _scene.Children.Add(_party);
        AddLayers(_scene, _foreground, 2);
        _frontCards.RenderTransform = _scenePosition;
        _frontHost.Children.Add(_frontCards);
        _scene.Children.Add(_frontHost);
        AddLayers(_scene, _effectBoosterBackdrop, 2);
        AddLayers(_scene, _effectBoosterTop, 2);
        // Uniform scene-wide effects cover the actual game layout, not the footer or dialogue.
        Grid.SetRowSpan(_effectBoosterScreenTint, 2);
        _scene.Children.Add(_effectBoosterScreenTint);
        _viewport.AddHandler(PointerPressedEvent, new PointerEventHandler((_, args) =>
        {
            if (_menuPlayback is null) return;
            _menuPlayback.Cancel();
            args.Handled = true;
        }), handledEventsToo: true);
        _viewport.Tapped += (_, args) =>
        {
            // Preserve clicks in the letterbox as well as the authored stage.
            if (ReferenceEquals(args.OriginalSource, _viewport) && AcknowledgeEffectBoosterFrame(userClick: true))
            {
                args.Handled = true;
                return;
            }
            if (_returnPlaying)
            {
                for (var source = args.OriginalSource as DependencyObject; source is not null && source != _viewport;
                    source = VisualTreeHelper.GetParent(source))
                    if (source is ButtonBase or ScrollBar) return;
                args.Handled = true;
                AcknowledgeReturn();
                return;
            }
            if (_advanceMessage is not { } advance || _busy || _disconnected || _closing is not null) return;
            for (var source = args.OriginalSource as DependencyObject; source is not null && source != _viewport;
                source = VisualTreeHelper.GetParent(source))
            {
                if (source is ButtonBase or ScrollBar) return;
            }
            args.Handled = true;
            advance();
        };
        _viewport.RightTapped += (_, args) =>
        {
            if (AcknowledgeEffectBoosterFrame(userClick: true))
            {
                args.Handled = true;
                return;
            }
            if (!_busy && !_disconnected && _closing is null &&
                (CancelFieldTarget() || _battle.TryCancelTargetFromBlank(args.OriginalSource as DependencyObject)))
            {
                args.Handled = true;
                return;
            }
            bool skinBack = CanUseSkinBackground;
            if (!skinBack && !CanSwitchCamp(!_camping)) return;
            if (_partyVisible)
            {
                var position = args.GetPosition(_party);
                foreach (var card in _party.Children.OfType<Viewbox>())
                {
                    var bounds = card.TransformToVisual(_party).TransformBounds(new Windows.Foundation.Rect(
                        0, 0, card.ActualWidth, card.ActualHeight));
                    if (bounds.Contains(position)) return;
                }
            }
            for (var source = args.OriginalSource as DependencyObject; source is not null && source != _viewport;
                source = VisualTreeHelper.GetParent(source))
            {
                if (source is ButtonBase or ScrollBar ||
                    source is Viewbox && VisualTreeHelper.GetParent(source) is Panel parent &&
                    (parent == _campCards || parent.Parent == _areaRows)) return;
            }
            args.Handled = true;
            if (skinBack) RunInput(new JsonObject { ["command"] = "skin_background" });
            else RunCamp(!_camping);
        };
        _viewport.AddHandler(PointerWheelChangedEvent, new PointerEventHandler(OpenLogFromWheel), handledEventsToo: true);
        _messageScroll.AddHandler(PointerWheelChangedEvent, new PointerEventHandler(OpenLogFromWheel), handledEventsToo: true);
        PreviewKeyDown += OnAdventureKeyDown;
        PreviewKeyUp += OnAdventureKeyUp;
        _holdCtrl.Tick += (_, _) => TickCtrlAdvance();
        _scenarioWaitTimer.Tick += PollScenarioWait;
        _effectBoosterWaitTimer.Tick += PollEffectBoosterPlayback;
        _effectBoosterContinue.Visibility = Visibility.Collapsed;
        PadNavigation.Bind(_effectBoosterContinue, () => AcknowledgeEffectBoosterFrame(userClick: true));
        void ActiveChanged(object sender, WindowActivatedEventArgs args)
        {
            _active = args.WindowActivationState != WindowActivationState.Deactivated;
            if (!_active)
            {
                CancelControlAdvanceForShortcut();
                _captureSpace = false;
                _menuPlayback?.Cancel();
            }
        }
        window.Activated += ActiveChanged;
        Unloaded += (_, _) => window.Activated -= ActiveChanged;
        AutomationProperties.SetAutomationId(_message, "AdventureMessage");
        AutomationProperties.SetAutomationId(_speakerPortrait, "AdventureSpeakerPortrait");
        _messageBody.ColumnDefinitions.Add(new() { Width = GridLength.Auto });
        _messageBody.ColumnDefinitions.Add(new());
        SetColumn(_message, 1);
        SetColumn(_glyphMessage, 1);
        _message.Margin = _glyphMessage.Margin = new Thickness(0, 9, 0, 9);
        _messageBody.Margin = new Thickness(DialogueLines.Inset, 0, DialogueLines.Inset, 0);
        _message.LineStackingStrategy = _glyphMessage.LineStackingStrategy = LineStackingStrategy.BlockLineHeight;
        _message.LineHeight = _message.FontSize * 1.1;
        _messageBody.Children.Add(_message);
        _messageBody.Children.Add(_glyphMessage);
        _largeDialogueArtLayer.Children.Add(_largeDialogueArt);
        AttachNativeGlyphLayer();
        _messageScroll.Content = _messageBody;
        AutomationProperties.SetAutomationId(_messageScroll, "AdventureMessageScroll");
        AutomationProperties.SetName(_messageScroll, "会話本文");
        _messageScroll.ViewChanging += (_, args) => _messageScrollTarget = args.FinalView.VerticalOffset;
        _messageScroll.ViewChanged += (_, args) =>
        {
            if (!args.IsIntermediate) _messageScrollTarget = _messageScroll.VerticalOffset;
        };
        var narration = new Grid
        {
            Width = DialogueWidth, Height = DialogueHeight,
            Children =
            {
                _largeDialogueArtLayer, _messageScroll, _speakerPortrait,
                _dialogueBorder
            },
            Background = _dialogueBackground,
        };
        AutomationProperties.SetAutomationId(narration, "AdventureDialogue");
        var frame = new Viewbox { Child = narration };
        _dialog.Children.Add(WithShadow(frame, blur: 16, depth: 5));
        _choiceScroll.Content = _choices;
        AutomationProperties.SetAutomationId(_choiceScroll, "AdventureChoices");
        AutomationProperties.SetName(_choiceScroll, "選択肢");
        // The Windows overlay scrollbar may disappear until hovered. Give overflowing choice lists
        // persistent page controls without adding a row, altering the authored bars, or shrinking text.
        var choiceHost = _choiceHost;
        choiceHost.Children.Add(_choiceScroll);
        var choicePageUp = CompactIconButton(Symbol.Up, "上の選択肢を見る");
        var choicePageDown = CompactIconButton(Symbol.Up, "下の選択肢を見る");
        if (choicePageDown.Content is FrameworkElement downGlyph)
        {
            downGlyph.RenderTransformOrigin = new(.5, .5);
            downGlyph.RenderTransform = new RotateTransform { Angle = 180 };
        }
        choicePageUp.VerticalAlignment = VerticalAlignment.Top;
        choicePageDown.VerticalAlignment = VerticalAlignment.Bottom;
        var pagingButtons = new[] { choicePageUp, choicePageDown };
        var originalPagingStyle = (choicePageUp.Background, choicePageUp.Foreground,
            choicePageUp.BorderBrush, choicePageUp.BorderThickness);
        var pagingBackground = Brush(0x292420);
        var pagingBorder = Brush(0x87755A);
        var choicePaging = new Grid
        {
            Width = 36, HorizontalAlignment = HorizontalAlignment.Right,
            RenderTransform = new TranslateTransform { X = 36 }, Visibility = Visibility.Collapsed,
            Children = { choicePageUp, choicePageDown }
        };
        choiceHost.Children.Add(choicePaging);
        double pageStep() => Math.Max(44, _choiceScroll.ViewportHeight - 44);
        choicePageUp.Click += (_, _) => _choiceScroll.ChangeView(null,
            Math.Max(0, _choiceScroll.VerticalOffset - pageStep()), null);
        choicePageDown.Click += (_, _) => _choiceScroll.ChangeView(null,
            Math.Min(_choiceScroll.ScrollableHeight, _choiceScroll.VerticalOffset + pageStep()), null);
        void UpdateChoicePaging()
        {
            if (_choiceScroll.ViewportHeight <= 0) return;
            bool overflow = _choiceScroll.ScrollableHeight > 1;
            var visibility = overflow ? Visibility.Visible : Visibility.Collapsed;
            if (choicePaging.Visibility != visibility) choicePaging.Visibility = visibility;
            bool canGoUp = _choiceScroll.VerticalOffset > 1;
            bool canGoDown = _choiceScroll.VerticalOffset < _choiceScroll.ScrollableHeight - 1;
            if (choicePageUp.IsEnabled != canGoUp) choicePageUp.IsEnabled = canGoUp;
            if (choicePageDown.IsEnabled != canGoDown) choicePageDown.IsEnabled = canGoDown;
        }
        _choiceScroll.LayoutUpdated += (_, _) => UpdateChoicePaging();
        _choiceScroll.ViewChanged += (_, _) => UpdateChoicePaging();
        _dialog.Children.Add(choiceHost);
        var dialogueArea = new Grid { IsHitTestVisible = false };
        _scene.Children.Add(dialogueArea);
        SetRowSpan(_dialog, 2);
        _scene.Children.Add(_dialog);
        // The original effect wait accepts a click anywhere on the game scene.
        // Leave the footer outside it so saving and settings remain usable.
        Grid.SetRowSpan(_effectBoosterContinue, 2);
        _scene.Children.Add(_effectBoosterContinue);
        dialogueArea.SizeChanged += (_, args) =>
        {
            _sceneViewportHeight = args.NewSize.Height;
            FitSceneLayers(args.NewSize.Width, _sceneViewportHeight);
            double top = Math.Clamp(args.NewSize.Height * .14, 12, 100);
            _campCards.Margin = new Thickness(CardInset, top, CardInset, 0);
            FitDialogue();
        };
        // Reserve the same reading position even when a scene hides its party.
        _scene.SizeChanged += (_, _) => FitDialogue();
        _viewport.SizeChanged += (_, _) => FitDialogue();
        // The shell may fit a fixed logical height into a smaller window without
        // changing the adventure's own size. Refit after that outer transform.
        void WindowResized(object sender, WindowSizeChangedEventArgs args) => DispatcherQueue.TryEnqueue(FitDialogue);
        window.SizeChanged += WindowResized;
        Unloaded += (_, _) => window.SizeChanged -= WindowResized;
        void FitDialogue()
        {
            double width = _scene.ActualWidth, height = _scene.ActualHeight;
            if (width <= 0 || height <= 0) return;
            double scale = Math.Max(1, Math.Min(width / SceneWidth, height / SceneHeight));
            scale = Math.Min(scale, Math.Max(0, width - 24) / DialogueWidth);
            scale = Math.Min(scale, Math.Max(0, height - 64) / (DialogueTop + DialogueHeight));
            double top = DialogueTop * scale;
            _dialog.Margin = new Thickness(0, top, 0, 0);
            bool classic = ClassicLayout;
            UpdateDialogueFrame();
            double outlineWidth = _dialog.BorderThickness.Left + _dialog.BorderThickness.Right;
            double outlineHeight = _dialog.BorderThickness.Top + _dialog.BorderThickness.Bottom;
            foreach (var button in pagingButtons)
            {
                // On the modern layout the arrows may be over a bright portrait or HP bar.
                // Give them a stable dark surface; keep system high-contrast and classic styles.
                bool themed = !classic && !UseContrastTheme;
                button.Background = themed ? pagingBackground : originalPagingStyle.Background;
                button.Foreground = themed ? Ivory : originalPagingStyle.Foreground;
                button.BorderBrush = themed ? pagingBorder : originalPagingStyle.BorderBrush;
                button.BorderThickness = themed ? new Thickness(1) : originalPagingStyle.BorderThickness;
            }
            // Compatibility retains the original geometry, font ratios, and bars.
            if (classic)
            {
                _dialog.Width = frame.Width = DialogueWidth * scale;
                frame.Height = DialogueHeight * scale;
                _choiceScroll.Margin = new Thickness(0);
                choicePaging.RenderTransform = new TranslateTransform { X = 36 };
                _choiceScroll.MaxHeight = SceneHeight - DialogueTop - DialogueHeight;
                return;
            }
            // Scale the whole authored message (including its portrait, line breaks,
            // inline glyphs and alignment) rather than changing its logical text width.
            double zoom = SharedTable ? Math.Min(_viewport.ActualWidth / SceneWidth, _viewport.ActualHeight / SceneHeight) : 1;
            if (zoom <= 0) return;
            double shellScale = _viewport.TransformToVisual(null).TransformBounds(
                new Windows.Foundation.Rect(0, 0, 100, 100)).Width / 100;
            if (shellScale <= 0 || !double.IsFinite(shellScale)) shellScale = 1;
            double screenZoom = zoom * shellScale;
            double bodyScale = Math.Min(scale, Math.Max(1 / screenZoom, scale * .80));
            double choiceScale = Math.Max(1, Math.Min(_viewport.ActualWidth * shellScale / 1600,
                _viewport.ActualHeight * shellScale / 900)) / screenZoom;
            _choices.SetModernScale(choiceScale);
            frame.Width = DialogueWidth * bodyScale;
            _dialog.Width = frame.Width + outlineWidth;
            frame.Height = DialogueHeight * bodyScale;
            // Choice text is independent of the message scale. Allow the choice list
            // to cover the party row, and scroll only after using the available scene.
            _choiceScroll.MaxHeight = Math.Max(0, height - top - frame.Height - _dialog.Spacing - outlineHeight - 4 / zoom);
            // Keep the page controls reachable even at narrow widths.
            double pageOffset = Math.Clamp((width - _dialog.Width) / 2 - 2, 0, 36);
            choicePaging.RenderTransform = new TranslateTransform { X = pageOffset };
            _choiceScroll.Margin = new Thickness(0, 0, 36 - pageOffset, 0);
        }
        _choiceHost.Visibility = Visibility.Collapsed;
        _dialog.Visibility = Visibility.Collapsed;
        _party.Visibility = Visibility.Collapsed;

        AutomationProperties.SetAutomationId(_camp, "AdventureCamp");
        AutomationProperties.SetAutomationId(_table, "AdventureTable");
        _areaModes.Children.Add(_camp);
        _areaModes.Children.Add(_table);
        _camp.Click += (_, _) => RunCamp(true);
        PadNavigation.Register(_camp, () => RunCamp(true));
        _table.Click += (_, _) => RunCamp(false);
        PadNavigation.Register(_table, () => RunCamp(false));
        var documents = new MenuFlyout();
        var attachments = new MenuFlyoutItem { FontFamily = UiFonts.For(FontRole.MenuItem), Text = "添付文書" };
        attachments.Click += async (_, _) => await WithOverlayAsync(() => ReadAttachmentsAsync(work));
        var history = new MenuFlyoutItem { FontFamily = UiFonts.For(FontRole.MenuItem), Text = "会話ログ", KeyboardAcceleratorTextOverride = "F5" };
        history.Click += async (_, _) => await ShowLogAsync();
        if (!_skinSystem) documents.Items.Add(attachments);
        documents.Items.Add(history);
        var temporaryFont = new ToggleMenuFlyoutItem { FontFamily = UiFonts.For(FontRole.MenuItem), Text = "一時的に等幅フォントを使う" };
        temporaryFont.Click += (_, _) =>
        {
            _temporaryMonospace = temporaryFont.IsChecked;
            ApplyMessageFont();
        };
        documents.Items.Add(temporaryFont);
        var classicLayout = new ToggleMenuFlyoutItem
        {
            FontFamily = UiFonts.For(FontRole.MenuItem),
            Text = "互換レイアウトを使う", IsChecked = _temporaryClassicLayout
        };
        void SetAdventureLayout(bool classic)
        {
            classicLayout.IsChecked = _temporaryClassicLayout = classic;
            ResizeScene();
            FitDialogue();
        }
        classicLayout.Click += (_, _) => SetAdventureLayout(classicLayout.IsChecked);
        documents.Items.Add(classicLayout);
        documents.Items.Add(new MenuFlyoutSeparator());
        var screenshot = new MenuFlyoutItem { FontFamily = UiFonts.For(FontRole.MenuItem), Text = "スクリーンショットを保存…" };
        screenshot.Click += async (_, _) => await WithOverlayAsync(SaveScreenshotAsync);
        var fullScreen = new MenuFlyoutItem { FontFamily = UiFonts.For(FontRole.MenuItem), Text = "全画面表示を切り替え", KeyboardAcceleratorTextOverride = "F11" };
        fullScreen.Click += (_, _) => toggleFullScreen();
        documents.Items.Add(screenshot);
        documents.Items.Add(fullScreen);
        documents.Items.Add(new MenuFlyoutSeparator());
        OperationModeMenu.Add(documents, () => CanToggleSceneUtility, ToggleSceneUtility, () =>
        {
            NumericDisplay.SetDebug(!NumericDisplay.Debug);
            Report(NumericDisplay.Debug ? "デバッグモードを有効にしました。" : "デバッグモードを解除しました。", InfoBarSeverity.Informational);
        });
        AddTraceMenu(documents);
        AddDebugCheckpointMenu(documents);
        _modeSettingsButton = StatusBar.SettingsButton(async () =>
        {
            if (_closing is not null) return;
            bool previousDefaultLayout = _settings().DefaultClassicLayout;
            await WithOverlayAsync(showSettings);
            if (previousDefaultLayout != _settings().DefaultClassicLayout)
                SetAdventureLayout(_settings().DefaultClassicLayout);
            ApplyMessageFont();
        });
        _leave.Foreground = Ivory;
        _abortAdventure.Click += async (_, _) => await LeaveAdventureAsync(confirmAbort: true);
        documents.Items.Insert(0, _abortAdventure);
        var reading = StatusBar.BarIconButton(Symbol.More, "冒険のメニュー");
        reading.Flyout = documents;
        UpdateMenu.Attach(reading, documents);
        var right = StatusBar.AdventureActions(_leave, reading, _modeSettingsButton);
        var balances = StatusBar.Balances(inn.SharedMoney, "AdventureSharedMoney", _money, out _sharedBalance);
        _footer = StatusBar.Create(_areaModes, balances, right);
        Grid.SetRow(_footer, 1);
        Children.Add(_footer);
        SetRowSpan(_numericEffectLayer, 2);
        Children.Add(_numericEffectLayer);
        AddTrialTools(saveTrialToolbarPosition);
        Children.Add(_panel);
        SizeChanged += (_, args) =>
        {
            double width = args.NewSize.Width, height = args.NewSize.Height;
            FitSceneLayers(width, _sceneViewportHeight);
            Clip = new RectangleGeometry { Rect = new Windows.Foundation.Rect(0, 0, width, height) };
        };

        PadNavigation.Bind(_leave, async () =>
        {
            if (_canSave && !_disconnected && !_camping)
                Suspend();
            else
                await LeaveAdventureAsync(confirmAbort: !_disconnected && _leaveLabel == "冒険を中止");
        });
        Loaded += (_, _) =>
        {
            NumericDisplay.Changed += RequestNumericRefresh;
            StartTraceMonitor();
            _pending = DisplayArrivalAsync(arrival, resumed, _lifetime.Token);
        };
        Unloaded += async (_, _) =>
        {
            NumericDisplay.Changed -= RequestNumericRefresh;
            StopTraceMonitor();
            _partyMotion?.Stop();
            _partyMotion = null;
            await CloseAsync();
        };
    }

    private async Task LeaveAdventureAsync(bool confirmAbort)
    {
        if (_busy || _closing is not null) return;
        _busy = true;
        RefreshCamp();
        if (_skinSystem)
        {
            try
            {
                bool cancel = !_inArea || _waitingForScenario;
                if (cancel && !_disconnected && XamlRoot is { } systemRoot)
                {
                    var confirmation = new CenteredActionDialog
                    {
                        XamlRoot = systemRoot, Title = "スキンの宿画面を閉じますか？",
                        Content = "実行中のイベントと、この画面を開いてからの変更を取り消します。",
                        PrimaryButtonText = "取り消して戻る", CloseButtonText = "キャンセル",
                        DefaultButton = ContentDialogButton.Close
                    };
                    if (await confirmation.ShowAsync() != ContentDialogResult.Primary) return;
                }
                if (!_disconnected)
                    await _engine.RequestAsync(new() { ["command"] = cancel ? "skin_system_cancel" : "skin_system_close" }, _lifetime.Token);
                await CloseAsync();
                await _returnToInn(false);
            }
            catch (Exception error) { Report(ErrorMessages.Describe(error), InfoBarSeverity.Error, error); }
            finally { _busy = false; if (_closing is null) RefreshCamp(); }
            return;
        }
        if (confirmAbort && XamlRoot is { } root)
        {
            var confirmation = new CenteredActionDialog
            {
                XamlRoot = root,
                Title = "冒険を中止しますか？",
                Content = "今回の冒険を保存せずに終了して、宿へ戻ります。",
                PrimaryButtonText = "中止して宿へ戻る",
                CloseButtonText = "キャンセル",
                DefaultButton = ContentDialogButton.Close
            };
            if (await confirmation.ShowAsync() != ContentDialogResult.Primary)
            {
                _busy = false;
                RefreshCamp();
                _leave.Focus(FocusState.Programmatic);
                return;
            }
        }
        await CloseAsync();
        await _returnToInn(_disconnected);
    }

    internal bool IsSkinSystem => _skinSystem;
    internal Task CloseAsync() { CloseTools(); StopTraceMonitor(); return _closing ??= ReleaseAsync(); }

    private async Task SaveScreenshotAsync()
    {
        if (_busy || _closing is not null || XamlRoot is not { } root) return;
        var includeTitle = new PointerCheckBox { FontFamily = UiFonts.For(FontRole.Body), Content = "作品名を画像に入れる", IsChecked = true };
        if (await new CenteredActionDialog { XamlRoot = root, Title = "スクリーンショット", Content = includeTitle,
            PrimaryButtonText = "画像を保存", CloseButtonText = "キャンセル" }.ShowAsync() != ContentDialogResult.Primary) return;
        if (_closing is not null) return;

        try
        {
            var bitmap = new RenderTargetBitmap();
            var settings = _settings();
            double contentRatio = (ActualHeight - _footer.ActualHeight) / ActualHeight;
            var caption = new Border
            {
                Background = Brush(OverlayCharcoal), CornerRadius = new CornerRadius(4), Padding = new Thickness(12, 4, 12, 4),
                Margin = new Thickness(12), Child = Text(_scenarioName, 18, Ivory),
                HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top
            };
            bool showTitle = includeTitle.IsChecked == true;
            if (showTitle) Children.Add(caption);
            try { await bitmap.RenderAsync(this); }
            finally { if (showTitle) Children.Remove(caption); }
            var pixels = (await bitmap.GetPixelsAsync()).ToArray();
            string directory = settings.ScreenshotDirectory;
            Directory.CreateDirectory(directory);
            string path = Path.Combine(directory, $"CardWirth-{DateTime.Now:yyyyMMdd-HHmmss-fff}.png");
            using (var file = new FileStream(path, FileMode.CreateNew, FileAccess.ReadWrite))
            using (var stream = file.AsRandomAccessStream())
            {
                var encoder = await BitmapEncoder.CreateAsync(BitmapEncoder.PngEncoderId, stream);
                double dpi = 96 * root.RasterizationScale;
                encoder.SetPixelData(BitmapPixelFormat.Bgra8, BitmapAlphaMode.Ignore,
                    (uint)bitmap.PixelWidth, (uint)bitmap.PixelHeight, dpi, dpi, pixels);
                if (!settings.CaptureStatusBar && bitmap.PixelHeight > 1)
                {
                    uint contentHeight = (uint)Math.Clamp(Math.Floor(bitmap.PixelHeight * contentRatio), 1, bitmap.PixelHeight);
                    encoder.BitmapTransform.Bounds = new BitmapBounds
                    {
                        Width = (uint)bitmap.PixelWidth,
                        Height = contentHeight
                    };
                }
                await encoder.FlushAsync();
            }
            _audio.PlaySystemEffect("Screenshot");
            if (!((App)Application.Current).NotifyScreenshotSaved(path))
                Report($"スクリーンショットを保存しました。{path}", InfoBarSeverity.Success);
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or ArgumentException
            or NotSupportedException or System.Runtime.InteropServices.COMException)
        {
            Report(L.Format("Error.Screenshot", ErrorMessages.Describe(error)), InfoBarSeverity.Error, error);
        }
    }

    private async Task ReadAttachmentsAsync(ScenarioView work)
    {
        if (_busy || _closing is not null || XamlRoot is null) return;
        using var cancellation = CancellationTokenSource.CreateLinkedTokenSource(_lifetime.Token);
        FrameworkElement content;
        try { content = new ScenarioAttachmentReader(work, await ScenarioFiles.AttachmentsAsync(work, cancellation.Token), cancellation.Token); }
        catch (OperationCanceledException) when (cancellation.IsCancellationRequested) { return; }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or EngineFailure or EngineDisconnectedException or LocalizedException)
        {
            content = Text("添付文書の一覧を読み込めませんでした。", 18);
        }
        if (_busy || _closing is not null || XamlRoot is null || cancellation.IsCancellationRequested) return;
        content.Height = Math.Clamp(ActualHeight * 0.55, 100, 440);
        try
        {
            await new CenteredActionDialog { XamlRoot = XamlRoot, Title = "添付文書",
                Content = content, CloseButtonText = "閉じる" }.ShowAsync();
        }
        finally { cancellation.Cancel(); }
    }

    private async Task ReleaseAsync()
    {
        _holdCtrl.Stop();
        _scenarioWaitTimer.Stop();
        ResetEffectBoosterInput();
        ClearEffectBoosterBackdrop();
        ClearEffectBoosterOverlay();
        _audio.StopEffectBoosterSound();
        _lifetime.Cancel();
        await _pending;
        await FinishDiagnosticsAsync();
        await _audio.ReleaseScenarioAsync();
        await _engine.DisposeAsync();
        _lifetime.Dispose();
    }

    private async Task DisplayArrivalAsync(JsonNode result, bool resumed, CancellationToken cancellation)
    {
        _busy = true;
        RefreshCamp();
        try
        {
            cancellation.ThrowIfCancellationRequested();
            CheckUtilityBattleBoundary(result);
            result = await ResolveStageCapturesAsync(result, cancellation);
            await _audio.ApplyScenarioResponseAsync(result, AssetPath, ReportAudio, _skinDeparture ? _scenarioMaterialIdentity + "#skin-departure" : _scenarioMaterialIdentity,
                _packedScenario,
                (request, token) => _engine.RequestAsync(request, token), cancellation);
            var message = new AdventureMessage(result);
            await message.DecodeGlyphsAsync(cancellation);
            if (!resumed) await PlayVisualTimelineAsync(result, cancellation);
            _log.AddMessage(message);
            if (await PlayReturnAsync(result, cancellation))
            {
                // Close only after this arrival task unwinds, otherwise CloseAsync
                // would await its own _pending task.
                DispatcherQueue.TryEnqueue(async () => { await CloseAsync(); await _returnToInn(false); });
                return;
            }
            await DisplayAsync(result, message, cancellation, resumed);
            if (await CloseForSkinCommandAsync(result, cancellation))
                DispatcherQueue.TryEnqueue(async () => await ReturnAfterSkinCommandAsync());
        }
        catch (OperationCanceledException) when (cancellation.IsCancellationRequested) { }
        catch (EngineDisconnectedException error) { HandleDisconnect(error); }
        catch (Exception error) { Report(L.Format("Error.AdventureDisplay", ErrorMessages.Describe(error)), InfoBarSeverity.Error, error); }
        finally
        {
            EndNextMenuPlayback();
            _busy = false;
            RefreshCamp();
            if (_closing is null) FocusCurrentAction();
        }
    }

    private void RunInput(string command, int id, string? reply = null) =>
        RunInput(new JsonObject { ["command"] = command, ["id"] = id }, reply);

    private async void RunInput(JsonObject input, string? reply = null, bool scriptedWait = false)
    {
        if (_busy || _disconnected || _closing is not null || _fieldTarget is not null || _waitingForScenario != scriptedWait) return;
        bool selectingOrder = input["command"]?.GetValue<string>() == "set_battle_action";
        if (!scriptedWait) _audio.PlaySystemEffect("Click");
        _busy = true;
        _leave.IsEnabled = false;
        _area.IsEnabled = false;
        _frontCards.IsHitTestVisible = _positionedCards.IsHitTestVisible = false;
        if (selectingOrder) _battle.SelectionLocked = true;
        else _battle.SetInputEnabled(false);
        RefreshCamp();
        foreach (var choice in _choices.Children.OfType<Button>()) choice.IsEnabled = false;
        var request = AdvanceAsync(input, reply, selectingOrder, _lifetime.Token);
        _pending = request;
        bool returnToInn = await request;
        if (_closing is not null) return;
        if (returnToInn)
        {
            if (_skinCommand is not null) await ReturnAfterSkinCommandAsync();
            else { await CloseAsync(); await _returnToInn(false); }
            return;
        }
        _busy = false;
        _leave.IsEnabled = true;
        _area.IsEnabled = !_disconnected && !_waitingForScenario;
        _frontCards.IsHitTestVisible = _positionedCards.IsHitTestVisible = !_disconnected && !_waitingForScenario;
        _battle.SetInputEnabled(!_disconnected && !_waitingForScenario);
        _battle.SelectionLocked = false;
        RefreshCamp();
        foreach (var choice in _choices.Children.OfType<Button>()) choice.IsEnabled = !_disconnected;
        if (_disconnected) _leave.Focus(FocusState.Programmatic);
        else FocusCurrentAction();
    }

    private async Task<bool> AdvanceAsync(JsonObject input, string? choice, bool selectingOrder, CancellationToken cancellation)
    {
        try
        {
            var result = await _engine.RequestAsync(input, cancellation);
            cancellation.ThrowIfCancellationRequested();
            CheckUtilityBattleBoundary(result);
            result = await ResolveStageCapturesAsync(result, cancellation);
            await _audio.ApplyScenarioResponseAsync(result, AssetPath, ReportAudio, _skinDeparture ? _scenarioMaterialIdentity + "#skin-departure" : _scenarioMaterialIdentity,
                _packedScenario,
                (request, token) => _engine.RequestAsync(request, token), cancellation);
            if (selectingOrder && _battle.ApplyOrders(result))
            {
                _canSave = result["can_save"]?.GetValue<bool>() == true;
                RefreshCamp();
                return false;
            }
            _log.Add(null, choice);
            if (result["visual_events"] is not JsonArray timeline || !timeline.Any(e => String(e?["kind"]) is "card_use" or "card_result"))
                foreach (string action in _battle.ActionLines(result)) _log.AddBattle(action);
            var message = new AdventureMessage(result);
            await message.DecodeGlyphsAsync(cancellation);
            await PlayVisualTimelineAsync(result, cancellation);
            _log.AddMessage(message);
            if (await CloseForSkinCommandAsync(result, cancellation)) return true;
            if (result["finished"]?.GetValue<bool>() == true &&
                result["phase"]?.GetValue<string>() is not ("game_over" or "battle_defeat"))
            {
                await PlayReturnAsync(result, cancellation);
                return true;
            }
            await PlayFieldMenuResultAsync(result, cancellation);
            await DisplayAsync(result, message, cancellation);
        }
        catch (OperationCanceledException) when (cancellation.IsCancellationRequested) { }
        catch (EngineDisconnectedException error) { HandleDisconnect(error); }
        catch (Exception error)
        {
            Report(L.Format("Error.AdventureChoice", ErrorMessages.Describe(error)), InfoBarSeverity.Error, error);
        }
        finally { EndNextMenuPlayback(); }
        return false;
    }

    private async Task<bool> CloseForSkinCommandAsync(JsonNode result, CancellationToken cancellation)
    {
        if (!_skinSystem || result["skin_command"] is not JsonObject command) return false;
        // The engine validates the vocabulary and saves the working inn before
        // any client UI is opened. Never dynamically invoke an authored method.
        var closed = await _engine.RequestAsync(new() { ["command"] = "skin_system_close" }, cancellation);
        if (closed["inn_saved"]?.GetValue<bool>() != true)
            throw new LocalizedException("スキンの宿画面の変更を保存できませんでした。");
        _skinCommand = (JsonObject)command.DeepClone();
        return true;
    }

    private async Task ReturnAfterSkinCommandAsync()
    {
        if (_closing is not null || _skinCommand is not { } command || _returnFromSkinCommand is null) return;
        await CloseAsync();
        await _returnFromSkinCommand(command);
    }

    private bool CanUseSkinBackground => _skinBackground && _inArea && !_busy && !_disconnected && _closing is null;

    private bool CanSwitchCamp(bool open) =>
        !_busy && !_disconnected && _closing is null && _inArea && _fieldTarget is null && open != _camping && (!open || _campAllowed);

    private async void RunCamp(bool open)
    {
        if (!CanSwitchCamp(open))
        {
            RefreshCamp();
            return;
        }
        await RunCampActionAsync(async cancellation =>
        {
            if (_next)
                await _engine.RequestAsync(new() { ["command"] = open ? "open_camp" : "close_camp" }, cancellation);
            _camping = open;
        });
        if (!_disconnected) (open ? _camp : _table).Focus(FocusState.Programmatic);
    }

    private async Task RunCampActionAsync(Func<CancellationToken, Task> action, bool allowPresentation = false)
    {
        if (_busy || (_waitingForScenario && !allowPresentation) || _disconnected || _closing is not null) return;
        _busy = true;
        RefreshCamp();
        async Task PerformAsync()
        {
            try { await action(_lifetime.Token); }
            catch (OperationCanceledException) when (_lifetime.IsCancellationRequested) { }
            catch (EngineDisconnectedException error) { HandleDisconnect(error); }
            catch (Exception error) { Report(ErrorMessages.Describe(error), InfoBarSeverity.Error, error); }
        }
        _pending = PerformAsync();
        await _pending;
        if (_closing is not null) return;
        _busy = false;
        RefreshCamp();
        if (_disconnected) _leave.Focus(FocusState.Programmatic);
    }

    private void HandleDisconnect(EngineDisconnectedException error)
    {
        if (_effectBoosterBackdrop.Source is not null)
        {
            ClearEffectBoosterBackdrop();
            ClearEffectBoosterOverlay();
        }
        _disconnected = true;
        _area.IsEnabled = false;
        _frontCards.IsHitTestVisible = _positionedCards.IsHitTestVisible = false;
        _battle.SetInputEnabled(false);
        _leaveLabel = "宿へ戻る";
        RefreshCamp();
        Report(L.Format("Error.AdventureDisconnect", ErrorMessages.Describe(error)), InfoBarSeverity.Error, error);
    }

    private void UpdateDialogueFrame()
    {
        bool classic = ClassicLayout;
        bool unified = !classic && !UseContrastTheme;
        // The modern choice list itself is a neutral keyboard focus target.
        // Compatibility mode retains the original focused-choice behaviour.
        _choiceScroll.IsTabStop = !classic;
        // A shared outline has a divider, not a noninteractive gap between panels.
        _dialog.Spacing = classic || unified ? 0 : 8;
        // The modern message and choice list share an outline but keep their
        // independent sizing, scroll positions and authored message contents.
        _dialog.Background = unified ? _dialogPanelBackground : null;
        _dialog.BorderBrush = unified ? _dialogPanelOutline : null;
        _dialog.BorderThickness = unified ? new Thickness(1) : new Thickness(0);
        _dialogueBackground.Color = classic ? AdventureChoicePanel.ClassicBackground
            : unified ? Windows.UI.Color.FromArgb(252, 42, 36, 33) : Windows.UI.Color.FromArgb(234, 49, 43, 39);
        _dialogueBorder.BorderBrush = unified ? _dialogPanelDivider : _legacyDialogueOutline;
        _dialogueBorder.BorderThickness = unified ? new Thickness(0, 0, 0, 1) : new Thickness(1, 1, 1, 2);
        // Without choices the outside frame already provides a bottom line.
        _dialogueBorder.Visibility = classic || (unified && _choiceHost.Visibility != Visibility.Visible)
            ? Visibility.Collapsed : Visibility.Visible;
    }

    private void ResizeScene()
    {
        bool shared = SharedTable;
        _scene.Width = shared ? SceneWidth : _viewport.ActualWidth;
        _scene.Height = shared ? SceneHeight : _viewport.ActualHeight;
        _party.SetClassicLayout(shared);
        bool classicDialogue = ClassicLayout;
        UpdateDialogueFrame();
        _choices.SetClassicLayout(classicDialogue);
        Grid.SetRowSpan(_frontHost, shared ? 2 : 1);
        Grid.SetRowSpan(_positionedHost, shared ? 2 : 1);
        Grid.SetRowSpan(_menuPlaybackHost, shared ? 2 : 1);
        _scene.Clip = shared ? SceneClip() : null;
        // Offstage cells must stay hidden until the scenario moves them into view.
        _background.Clip = SceneClip();
        _foreground.Clip = SceneClip();
        FitSceneLayers(_scene.Width, _sceneViewportHeight);

        static RectangleGeometry SceneClip() =>
            new() { Rect = new Windows.Foundation.Rect(0, 0, SceneWidth, SceneHeight) };
    }

    private void ReadSceneFraming(JsonNode? snapshot)
    {
        _sceneFrameRequired = snapshot?["scene_frame_required"] is JsonValue hint && hint.TryGetValue<bool>(out bool required)
            ? required : null;
    }

    private void FitSceneLayers(double sceneWidth, double sceneHeight)
    {
        // A plain, opaque full-stage EffectBooster result should not acquire black
        // margins when playback ends. Keep the authored coordinate frame intact;
        // extend only that exact solid color behind it in the responsive layout.
        _adventureBackdropBrush.Color = !SharedTable &&
            _inspectView?["battle"]?["auto_arrange"]?.GetValue<bool>() != false &&
            _uniformEffectBackground is { } fill ? fill : Windows.UI.Color.FromArgb(255, 20, 22, 21);
        if (_inspectView?["battle"]?["auto_arrange"]?.GetValue<bool>() == false &&
            _battle.TryGetAuthoredTransform(this, out var backgroundTransform) &&
            _battle.TryGetAuthoredTransform(_scene, out var stageTransform))
        {
            // The background and foreground cells share the live authored battle coordinates.
            _scene.RenderTransform = null;
            _background.RenderTransform = backgroundTransform;
            _foreground.RenderTransform = stageTransform;
            _effectBoosterBackdrop.RenderTransform = stageTransform;
            _effectBoosterTop.RenderTransform = stageTransform;
            _scenePosition.ScaleX = _scenePosition.ScaleY = stageTransform!.ScaleX;
            _scenePosition.TranslateX = stageTransform.TranslateX;
            _scenePosition.TranslateY = stageTransform.TranslateY;
            return;
        }
        if (SharedTable)
        {
            // Anchor every field layer to the same aspect-ratio-preserving logical stage.
            double zoom = Math.Min(_viewport.ActualWidth / SceneWidth, _viewport.ActualHeight / SceneHeight);
            _background.RenderTransform = _scene.RenderTransform = new CompositeTransform
            {
                ScaleX = zoom, ScaleY = zoom,
                TranslateX = (_viewport.ActualWidth - SceneWidth * zoom) / 2,
                TranslateY = (_viewport.ActualHeight - SceneHeight * zoom) / 2
            };
            _foreground.RenderTransform = _effectBoosterBackdrop.RenderTransform = _effectBoosterTop.RenderTransform = null;
            _scenePosition.ScaleX = _scenePosition.ScaleY = 1;
            _scenePosition.TranslateX = _scenePosition.TranslateY = 0;
            return;
        }
        _scene.RenderTransform = null;
        // Keep the existing responsive battle framing, including legacy engine hints.
        bool legacyCardFrame = _dialogueOverPositionedCards || _menuPlaybackHost.Visibility == Visibility.Visible ||
            ((_inArea || _waitingForScenario) && HasPositionedCards);
        bool screenTint = _inspectView is { } tintView && UsesScreenEffectBoosterDisplay(tintView);
        bool contain = (_sceneFrameRequired ?? legacyCardFrame) || _hasAuthoredBackgroundContent ||
            (!screenTint && _frozenEffectBoosterOverlay is not null) || _displayEffectBoosterOverlay is not null || _effectBoosterBackdrop.Source is not null ||
            (_inspectView is { } playback && UsesLiveEffectBoosterDisplay(playback));
        double width = contain ? sceneWidth : ActualWidth;
        double height = contain ? sceneHeight : ActualHeight;
        double scale = contain ? Math.Min(width / SceneWidth, height / SceneHeight)
            : Math.Max(width / SceneWidth, height / SceneHeight);
        double x = (width - SceneWidth * scale) / 2;
        double y = (height - SceneHeight * scale) / 2;
        foreach (var layer in new FrameworkElement[] { _background, _foreground, _effectBoosterBackdrop, _effectBoosterTop })
            layer.RenderTransform = new CompositeTransform { ScaleX = scale, ScaleY = scale, TranslateX = x, TranslateY = y };
        _scenePosition.ScaleX = _scenePosition.ScaleY = scale;
        _scenePosition.TranslateX = x;
        _scenePosition.TranslateY = y;
    }

    private void RefreshCamp()
    {
        _updateTools?.Invoke();
        _effectBoosterContinue.IsEnabled = !_busy && !_disconnected && _effectBoosterFrameId is not null;
        _camp.IsChecked = _camping;
        _table.IsChecked = !_camping;
        _camp.IsEnabled = !_busy && !_disconnected && _campAllowed && _fieldTarget is null;
        _table.IsEnabled = !_busy && !_disconnected && _fieldTarget is null;
        _areaModes.Visibility = !_skinSystem && !_skinDeparture && _inArea && !_disconnected ? Visibility.Visible : Visibility.Collapsed;
        bool showCamp = _inArea && _camping && !_disconnected;
        bool showTable = (_inArea || _waitingForScenario || _wsnDialogueScenery) && !showCamp && !_disconnected;
        _area.Visibility = showTable && _areaRows.Children.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
        // Authored cells remain visible during dialogue/camp even when the
        // interactive menu cards in the same plane are hidden.
        foreach (var tile in _positionedTiles)
            tile.Visibility = showTable ? Visibility.Visible : Visibility.Collapsed;
        _positionedHost.Visibility = (showTable && HasPositionedCards) || _layeredCells.Any(x => x.Plane == _positionedCards)
            ? Visibility.Visible : Visibility.Collapsed;
        _frontHost.Visibility = (showTable && HasPositionedCards) || _layeredCells.Any(x => x.Plane == _frontCards)
            ? Visibility.Visible : Visibility.Collapsed;
        FitSceneLayers(_scene.ActualWidth, _sceneViewportHeight);
        _campShade.Visibility = _campCards.Visibility = showCamp ? Visibility.Visible : Visibility.Collapsed;
        _campCards.IsHitTestVisible = !_busy;
        bool showSuspend = _canSave && !_disconnected && !showCamp;
        _leave.Content = showSuspend ? "冒険を中断" : _leaveLabel;
        _abortAdventure.Visibility = showSuspend && !_busy && _fieldTarget is null ? Visibility.Visible : Visibility.Collapsed;
        _leave.Visibility = showCamp ? Visibility.Collapsed : Visibility.Visible;
        _leave.IsEnabled = !showCamp && !_busy && _fieldTarget is null;
        TryQueueNumericRefresh();
    }

    private void FillCampCards()
    {
        _campCards.Children.Clear();
        _campCards.ColumnDefinitions.Clear();
        AddCard("荷物袋", "COMMAND7", _backpackAllowed ? OpenInventory : null);
        AddCard("パーティ情報", "FATHER", OpenPartyInfo);
        AddCard("セーブ", "COMMAND11", _canSave ? Save : null);
        AddCard("冒険を中断", "COMMAND9", _canSave ? Suspend : null);

        void AddCard(string label, string image, Action? action)
        {
            var card = CardFace.Command(label, image, action);
            var frame = new Viewbox { Child = card, StretchDirection = StretchDirection.DownOnly };
            Grid.SetColumn(frame, _campCards.ColumnDefinitions.Count);
            _campCards.ColumnDefinitions.Add(new ColumnDefinition());
            _campCards.Children.Add(frame);
        }
    }

    private async void OpenInventory()
    {
        InventoryView? inventory = null;
        await RunCampActionAsync(async cancellation =>
        {
            var result = await _engine.RequestAsync(new() { ["command"] = "adventure_inventory" }, cancellation);
            inventory = EngineClient.ReadInventory(result);
        });
        if (inventory is not null && _closing is null)
        {
            bool moves = inventory.SupportsSkillMoves && _engine.Supports("equip_skill") &&
                _engine.Supports("unequip_skill") && _engine.Supports("finish_skill_moves");
            async Task<InventoryView> Read(CancellationToken cancellation)
            {
                var result = await _engine.RequestAsync(new() { ["command"] = "adventure_inventory" }, cancellation);
                return EngineClient.ReadInventory(result) with { Revision = Guid.NewGuid().ToString("N") };
            }
            // Use the already-read snapshot for the initial open; all later
            // reads are live so a failed command cannot leave stale positions.
            bool firstRead = true;
            Task<InventoryView> Refresh() => firstRead
                ? Task.FromResult(Initial()) : CampInventoryExchangeAsync(Read);
            InventoryView Initial() { firstRead = false; return inventory with { Revision = Guid.NewGuid().ToString("N") }; }
            Task<InventoryView> Move(InventoryCard card, int? owner, int slot) => CampInventoryExchangeAsync(async cancellation =>
            {
                if (!moves || card.Kind != "skill" || !card.Movable) throw new LocalizedException("このカードは移せません。");
                var request = new JsonObject { ["command"] = owner.HasValue ? "unequip_skill" : "equip_skill",
                    ["member_slot"] = owner ?? slot, [owner.HasValue ? "skill_index" : "backpack_index"] = card.Index,
                    ["camp_skill_transfer"] = true };
                var result = await _engine.RequestAsync(request, cancellation);
                ApplyCampInventoryStatus(result);
                return await Read(cancellation);
            });
            async Task Leave()
            {
                if (moves && !_disconnected)
                    await CampInventoryExchangeAsync(async cancellation =>
                    {
                        var result = await _engine.RequestAsync(new() { ["command"] = "finish_skill_moves" }, cancellation);
                        ApplyCampInventoryStatus(result);
                        return true;
                    });
                ClosePanel();
            }
            var panel = new InventoryScreen(_inn, Leave, inventory,
                (anchor, slot) => OpenMemberInspector(anchor, slot,
                    _panel.Children.OfType<InventoryScreen>().FirstOrDefault()?.CurrentInventory ?? inventory),
                read: moves ? Refresh : null, move: moves ? Move : null);
            ShowPanel(panel, showStatusBar: false);
        }
    }

    private async Task<T> CampInventoryExchangeAsync<T>(Func<CancellationToken, Task<T>> exchange)
    {
        if (_busy || !_camping || _disconnected || _closing is not null || _waitingForScenario)
            throw new LocalizedException("キャンプの操作を完了できませんでした。");
        _busy = true;
        RefreshCamp();
        try
        {
            var task = exchange(_lifetime.Token);
            _pending = task;
            return await task;
        }
        catch (EngineDisconnectedException error) { HandleDisconnect(error); throw; }
        finally { _busy = false; if (_closing is null) RefreshCamp(); }
    }

    private void ApplyCampInventoryStatus(JsonNode result)
    {
        // Inventory changes update portraits/owned cards without replaying the
        // surrounding area's audio, animations or changing the camp panel.
        if (_inspectView is { } view)
        {
            foreach (string key in new[] { "members", "skill_members", "backpack", "party" })
                if (result[key] is { } value) view[key] = value.DeepClone();
            _party.ApplyAdventureStatus(view);
        }
    }

    private void OpenPartyInfo()
    {
        if (_busy || _waitingForScenario || _disconnected || _closing is not null) return;
        var detail = new StackPanel { Spacing = 10, Children = { Heading("パーティ情報") } };
        var close = CompactIconButton(Symbol.Back, "キャンプへ戻る", ClosePanel);
        close.HorizontalAlignment = HorizontalAlignment.Left;
        CenteredEntry? entry = null;
        if (_engine.Supports("adventure_rename_party") && String(_inspectView?["party_name"]) is { } current)
        {
            var nameLabel = Text("パーティ名", 17, Ink);
            var nameEntry = new CenteredEntry { Text = current, MaxLength = 18, PlaceholderText = "パーティ名" };
            entry = nameEntry;
            StyleEntry(nameEntry, 18);
            FormSizing.Entry(nameEntry,new string('名',18));
            AutomationProperties.SetName(nameEntry, "パーティ名");
            AutomationProperties.SetAutomationId(nameEntry, "AdventurePartyName");
            var apply = Button("変更する", primary: true);
            apply.HorizontalAlignment = HorizontalAlignment.Right;
            AutomationProperties.SetAutomationId(apply, "AdventurePartyNameApply");
            apply.IsEnabled = false;
            nameEntry.TextChanged += (_, _) => apply.IsEnabled = !_busy && nameEntry.Text != current &&
                nameEntry.Text.Length <= 18 && !nameEntry.Text.Any(char.IsControl);
            apply.Click += async (_, _) =>
            {
                if (_busy || _closing is not null || !apply.IsEnabled) return;
                string name = nameEntry.Text;
                apply.IsEnabled = nameEntry.IsEnabled = close.IsEnabled = false;
                bool changed = false;
                await RunCampActionAsync(async cancellation =>
                {
                    var result = await _engine.RequestAsync(new() { ["command"] = "adventure_rename_party", ["name"] = name }, cancellation);
                    changed = true;
                    ClosePanel();
                    // This response is a refreshed area, not a scenario event.
                    // Do not play audio, append logs or animate redealt cards.
                    await DisplayAsync(result, new AdventureMessage(result), cancellation, resumed: true);
                });
                if (!changed && _closing is null && !_disconnected)
                {
                    nameEntry.IsEnabled = close.IsEnabled = true;
                    apply.IsEnabled = nameEntry.Text != current;
                    nameEntry.Focus(FocusState.Programmatic);
                }
            };
            detail.Children.Add(nameLabel);
            detail.Children.Add(FormSizing.LeftField(nameEntry));
            detail.Children.Add(apply);
        }
        if (_money.Text.Length > 0)
            detail.Children.Add(Text($"パーティ所持金　{_money.Text}", 17, Ink, role: FontRole.Status));
        foreach (var member in _inn.Members)
            detail.Children.Add(Text(member, 18, Ink));
        detail.Children.Add(close);
        ShowPanel(new PageViewport(Cover(Page(detail), width: 580, height: double.PositiveInfinity), _footer, scroll: true));
        if (entry is not null) entry.Focus(FocusState.Programmatic);
        else close.Focus(FocusState.Programmatic);
    }

    private void ShowPanel(FrameworkElement content, bool showStatusBar = true)
    {
        _panel.Background = Brush(0x141615);
        _panel.Children.Add(content);
        _panel.Visibility = Visibility.Visible;
        _scene.Visibility = Visibility.Collapsed;
        _areaModes.Visibility = Visibility.Collapsed;
        _footer.Visibility = showStatusBar ? Visibility.Visible : Visibility.Collapsed;
    }

    private void ClosePanel()
    {
        _panel.Children.Clear();
        _panel.Visibility = Visibility.Collapsed;
        _scene.Visibility = Visibility.Visible;
        _footer.Visibility = Visibility.Visible;
        RefreshCamp();
        if (_camping) _camp.Focus(FocusState.Programmatic);
        else FocusCurrentAction();
    }

    private async void Save() => await RunCampActionAsync(async cancellation =>
    {
        bool debug = _engine.DebugEnvironmentId is not null;
        if (debug && !await RefreshDebugSaveAvailabilityAsync(cancellation)) return;
        var details = new StackPanel { Spacing = 8 };
        details.Children.Add(new TextBlock { FontFamily = UiFonts.For(FontRole.Dialog), Text = _scenarioName, TextWrapping = TextWrapping.Wrap });
        details.Children.Add(new TextBlock { FontFamily = UiFonts.For(FontRole.Dialog), Text = debug ? "保存先　検証用の宿" : $"保存先　{_inn.Name}", TextWrapping = TextWrapping.Wrap });
        if (debug || _hasSavedAdventure)
            details.Children.Add(new TextBlock { FontFamily = UiFonts.For(FontRole.Dialog), Text = debug ? "検証用の宿に新しい保存地点を追加します。以前の保存地点は残ります。" : "前回の冒険の記録に上書きします。", TextWrapping = TextWrapping.Wrap });

        var confirmation = new CenteredActionDialog
        {
            XamlRoot = XamlRoot, Title = "冒険の保存", Content = details,
            PrimaryButtonText = "保存して続ける", CloseButtonText = "キャンセル",
            DefaultButton = ContentDialogButton.Close
        };
        if (await confirmation.ShowAsync() != ContentDialogResult.Primary) return;

        await _engine.RequestAsync(new() { ["command"] = "save_adventure" }, cancellation);
        if (!debug) _hasSavedAdventure = true;
        Report(debug ? "チェックポイントを保存しました。" : "冒険を保存しました。", InfoBarSeverity.Success);
    });

    private async void Suspend()
    {
        if (_busy || !_canSave || _disconnected || _closing is not null) return;
        bool suspended = false;
        await RunCampActionAsync(async cancellation =>
        {
            if (_engine.DebugEnvironmentId is not null && !await RefreshDebugSaveAvailabilityAsync(cancellation)) return;
            var confirmation = new CenteredActionDialog
            {
                XamlRoot = XamlRoot, Title = "冒険を中断しますか？",
                Content = new TextBlock
                {
                    FontFamily = UiFonts.For(FontRole.Dialog),
                    Text = _engine.DebugEnvironmentId is not null ? "検証地点として保存し、通常の宿に戻ります。検証用の宿から再開できます。" : _hasSavedAdventure
                        ? "現在の状態で中断データを上書きして宿に戻ります。宿の「冒険の再開」から続きを遊べます。"
                        : "現在の状態を保存して宿に戻ります。宿の「冒険の再開」から続きを遊べます。",
                    TextWrapping = TextWrapping.Wrap
                },
                PrimaryButtonText = "中断して宿へ戻る", CloseButtonText = "キャンセル",
                DefaultButton = ContentDialogButton.Close
            };
            if (await confirmation.ShowAsync() != ContentDialogResult.Primary) return;
            var result = await _engine.RequestAsync(new() { ["command"] = "suspend" }, cancellation);
            suspended = result["adventure_saved"]?.GetValue<bool>() == true;
            if (!suspended) Report("中断データを確認できませんでした。冒険は続けられます。", InfoBarSeverity.Error);
        }, allowPresentation: true);
        if (!suspended || _closing is not null) return;
        await CloseAsync();
        await _returnToInn(true);
    }

    private async void AcceptDefeat()
    {
        if (_busy || _disconnected || _closing is not null || XamlRoot is null) return;
        bool accepted = false;
        await RunCampActionAsync(async cancellation =>
        {
            var details = new TextBlock
            {
                FontFamily = UiFonts.For(FontRole.Dialog),
                Text = "パーティは解散し、冒険者はアルバムに記録されます。パーティの所持金と持ち物は失われます。この操作は取り消せません。",
                TextWrapping = TextWrapping.Wrap
            };
            var confirmation = new CenteredActionDialog
            {
                XamlRoot = XamlRoot, Title = "全滅の結果を受け入れますか？", Content = details,
                PrimaryButtonText = "受け入れる", CloseButtonText = "キャンセル",
                DefaultButton = ContentDialogButton.Close
            };
            if (await confirmation.ShowAsync() != ContentDialogResult.Primary) return;
            var result = await _engine.RequestAsync(new() { ["command"] = "accept_defeat" }, cancellation);
            accepted = result["inn_saved"]?.GetValue<bool>() == true;
            if (!accepted) Report("全滅の結果を保存できませんでした。", InfoBarSeverity.Error);
        });
        if (!accepted || _closing is not null) return;
        await CloseAsync();
        await _returnToInn(false);
    }

    private void ApplyMessageFont()
    {
        var settings = _settings();
        var message = _displayedMessage;
        bool monospace = _temporaryMonospace || (settings.DialogueFontMode switch
        {
            DialogueFontMode.AlwaysMonospace => true,
            DialogueFontMode.AlwaysNormal => false,
            _ => message?.Monospace == true
        });
        _message.FontFamily = UiFonts.ForDialogue(settings, monospace);
        _glyphMessage.FontFamily = _message.FontFamily;
        bool showGlyphs = message?.HasImages == true;
        _glyphMessage.Visibility = showGlyphs ? Visibility.Visible : Visibility.Collapsed;
        _message.Visibility = showGlyphs ? Visibility.Collapsed : Visibility.Visible;
        AutomationProperties.SetAutomationId(_message, showGlyphs ? "" : "AdventureMessage");
        AutomationProperties.SetAutomationId(_glyphMessage, showGlyphs ? "AdventureMessage" : "");
        _glyphMessage.Blocks.Clear();
        ClearNativeGlyphs();
        if (message is null || showGlyphs)
        {
            _message.Inlines.Clear();
            AutomationProperties.SetName(_message, "");
        }
        else message.Display(_message, _useWsnMessageLayout, _speakerPortrait.Source is not null);
        if (showGlyphs && message is not null)
        {
            // Some authors put tiny BMP annotations alone on a line above the text.
            // Use a compact line grid for that authored layout rather than separating the ruby
            // from its word with the normal WinUI paragraph line spacing.
            bool annotation = message.HasGlyphOnlyAnnotationLine();
            _glyphMessage.LineHeight = annotation ? _glyphMessage.FontSize : _message.LineHeight;
            message.Display(_glyphMessage, _useWsnMessageLayout, _speakerPortrait.Source is not null, AddNativeGlyph);
        }
    }

    private async Task DisplayAsync(JsonNode result, AdventureMessage message, CancellationToken cancellation, bool resumed = false, bool returnPresentation = false)
    {
        cancellation.ThrowIfCancellationRequested();
        if (result["debug_checkpoint_warning"]?.GetValue<string>() is { } warning)
            Report(result["source_verified"]?.GetValue<bool>() == false
                ? "シナリオが変更されたため、この試行は保存できません。復元または再テストしてください。"
                : "自動保存できませんでした。" + warning, InfoBarSeverity.Warning);
        CheckUtilityBattleBoundary(result);
        CancelFieldTarget(restoreFocus: false);
        bool wasShared = SharedTable;
        bool wasClassic = ClassicLayout;
        ReadSceneFraming(result);
        _inspectView = result;
        // Do this even for pending dialogue and EffectBooster frames; the
        // party faces are retained between all non-battle adventure replies.
        if (!returnPresentation) _party.ApplyAdventureStatus(result);
        if (wasShared != SharedTable || wasClassic != ClassicLayout) ResizeScene();
        _advanceMessage = _autoAdvanceMessage = null;
        _messageChoice = false;
        _scenarioWaitTimer.Stop();
        _scenarioWaitId = null;
        string? phase = result["phase"]?.GetValue<string>();
        ResetEffectBoosterInput();
        _waitingForScenario = phase is "wait" or "capture_stage" or EffectBoosterPlaybackPhase;
        bool finished = result["finished"]?.GetValue<bool>() == true;
        _canSave = !_skinSystem && !_skinDeparture && !finished &&
            (!_waitingForScenario || phase is EffectBoosterPlaybackPhase or "capture_stage") &&
            result["can_save"]?.GetValue<bool>() == true;
        bool backdropReady = await ShowEffectBoosterBackdropAsync(result, cancellation);
        if (phase == EffectBoosterPlaybackPhase)
        {
            if (_effectBoosterSceneView is { } previous && SameEffectBoosterScene(previous, result))
            {
                _effectBoosterSceneView = result;
                bool overlayReady = backdropReady && await ShowEffectBoosterFrameAsync(result, cancellation);
                FitSceneLayers(_scene.ActualWidth, _sceneViewportHeight);
                StartEffectBoosterPlayback(result, overlayReady);
                return;
            }
            _effectBoosterSceneView = result;
        }
        else
        {
            _effectBoosterSceneView = null;
            if (phase != "capture_stage") ClearEffectBoosterOverlay();
        }
        _area.IsEnabled = !_waitingForScenario;
        _frontCards.IsHitTestVisible = _positionedCards.IsHitTestVisible = !_waitingForScenario;
        var scenes = result["background_layers"] is JsonArray layers
            ? layers.ToArray() : [result["background"]];
        await LoadLayersAsync(scenes, cancellation);
        bool effectBoosterFrameReady = phase != EffectBoosterPlaybackPhase ||
            (backdropReady && await ShowEffectBoosterFrameAsync(result, cancellation));

        bool inBattle = result["battle"] is JsonObject;
        SetPartyVisible(!inBattle && result["party_visible"]?.GetValue<bool>() != false,
            immediate: inBattle || resumed || _effectBoosterBackdrop.Source is not null);
        if (result["money"]?.GetValue<int>() is int money) _money.Text = StatusBar.FormatMoney(money);
        if (inBattle && _money.Text.Length == 0) _money.Text = StatusBar.FormatMoney(_inn.PartyMoney);
        _sharedBalance.Visibility = inBattle ? Visibility.Collapsed : Visibility.Visible;
        // Dialogue clears the table. Remember its framing through consecutive messages.
        _dialogueOverPositionedCards = phase == "message" && !finished && !inBattle &&
            (_dialogueOverPositionedCards || HasPositionedCards);
        _inArea = !finished && phase == "area";
        _skinBackground = (_skinSystem || _skinDeparture) && _engine.Supports("skin_background") && result["skin_background"]?.GetValue<bool>() == true;
        _campAllowed = !_skinSystem && !_skinDeparture && _inArea && result["restrictions"]?["camp"]?.GetValue<bool>() != true;
        _backpackAllowed = result["restrictions"]?["backpack"]?.GetValue<bool>() != true;
        _camping = _campAllowed && result["camp_open"]?.GetValue<bool>() == true;
        if (_next)
        {
            if (inBattle || finished) _lastNextTable = null;
            else if ((result["cards"] ?? result["scene_cards"]) is JsonArray table) _lastNextTable = table;
        }
        if (inBattle || finished) _visibleAreaCards.Clear();
        else if (resumed && (result["cards"] ?? result["scene_cards"]) is JsonArray restoredCards)
        {
            // A restored message or camp can cover a table that has already been seen.
            // Remember its cards so dismissing the cover does not deal them a second time.
            _visibleAreaCards = restoredCards.OfType<JsonObject>().Select(AreaCardKey).ToHashSet();
        }
        // A grouped WSN table can depict the dialogue itself, including
        // non-interactive moved cards. Older engines omit this optional scenery.
        _wsnDialogueScenery = _wsn && phase == "message" && !finished && !inBattle &&
            result["scene_cards"] is JsonArray;
        var areaCards = (_waitingForScenario || _wsnDialogueScenery) && !inBattle
            ? (result["scene_cards"] ?? result["cards"]) as JsonArray
            : _inArea ? result["cards"] as JsonArray : null;
        await DisplayAreaAsync(areaCards, cancellation, animateNew: !resumed, dialogueScenery: _wsnDialogueScenery);
        if (_inArea && !_skinSystem && !_skinDeparture) FillCampCards();
        RefreshCamp();
        _leaveLabel = _skinSystem ? "通常の宿へ戻る" : _inArea || inBattle || _waitingForScenario ? "冒険を中止" : "宿へ戻る";
        RefreshCamp();
        var portrait = phase == "message" ? await ReadSpeakerPortraitAsync(result) : null;
        cancellation.ThrowIfCancellationRequested();
        _messageBody.ColumnDefinitions[0].Width = new GridLength(portrait is null ? 0 : DialogueLines.PortraitInset);
        ScenarioDensityArt.SetSource(_speakerPortrait, portrait);
        _speakerPortrait.Visibility = portrait is null ? Visibility.Collapsed : Visibility.Visible;
        ShowLargeDialogueArt(result, portrait);
        _useWsnMessageLayout = _wsn || result["message_layout"] is JsonObject;
        _displayedMessage = phase == "battle" || _waitingForScenario ? null : message;
        ApplyMessageFont();
        _messageScrollTarget = 0;
        _messageScroll.ChangeView(null, 0, null, disableAnimation: true);
        _choices.Children.Clear();
        _choices.SetPreferredColumns(null);
        _choiceScroll.ChangeView(null, 0, null, disableAnimation: true);
        Action? advanceMessage = null, autoAdvanceMessage = null;
        int? automaticChoice = result["auto_advance_choice"] is JsonValue marker &&
            marker.TryGetValue<int>(out int automaticId) ? automaticId : null;
        if (!finished && !_waitingForScenario && result["choices"] is JsonArray { Count: > 0 } choices)
        {
            uint? requestedColumns = result["selection_columns"]?.GetValue<uint>();
            _choices.SetPreferredColumns(requestedColumns is uint requested ? (int)Math.Clamp(requested, 1u, (uint)DialogueLines.WindowWidth) : null);

            foreach (var item in choices)
            {
                if (item is null) continue;
                int id = item["id"]!.GetValue<int>();
                string label = item["label"]!.GetValue<string>();
                string caption = label is "ＯＫ" ? "OK" : label;
                void Choose() => RunInput("choose", id, choices.Count == 1 && (id == automaticChoice || caption == "OK") ? null : label);
                bool singleMessageChoice = phase == "message" && choices.Count == 1;
                _choices.AddChoice(caption, Choose, $"AdventureChoice-{id}",
                    singleMessageChoice ? id == automaticChoice ? "進む：Space／Ctrlを長押し" : "進む：Space" : null);
                if (singleMessageChoice)
                {
                    advanceMessage = Choose;
                    if (id == automaticChoice) autoAdvanceMessage = Choose;
                }
            }
        }
        _canAcceptDefeat = finished && result["can_accept_defeat"]?.GetValue<bool>() == true;
        if (_canAcceptDefeat)
        {
            _leaveLabel = "結果を取り消して宿に戻る";
            RefreshCamp();

            _choices.AddChoice("結果を受け入れて宿に戻る", () => AcceptDefeat(), defeat: true);
        }
        _choiceHost.Visibility = _choices.Children.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
        UpdateDialogueFrame();
        _dialog.Visibility = !_waitingForScenario &&
            (portrait is not null || (phase != "battle" && message.Text.Length > 0) || _choices.Children.Count > 0)
            ? Visibility.Visible : Visibility.Collapsed;
        if (_waitingForScenario) _battle.SetInputEnabled(false);
        await _battle.DisplayAsync(result, card => ReadCardImageAsync(card, portrait: true), cancellation, resumed || CtrlDown());
        FitSceneLayers(_scene.ActualWidth, _sceneViewportHeight);
        _advanceMessage = advanceMessage;
        _autoAdvanceMessage = autoAdvanceMessage;
        _messageChoice = phase == "message" && !finished && _choices.Children.Count > 0;
        if (_autoAdvanceMessage is null) _holdCtrl.Stop();
        if (phase == "wait") StartScenarioWait(result);
        else if (phase == EffectBoosterPlaybackPhase) StartEffectBoosterPlayback(result, effectBoosterFrameReady);
        else if (phase == "capture_stage") Report("演出用の画面を取り込めませんでした。冒険を中止できます。", InfoBarSeverity.Warning);
        else if (!finished && !_inArea && phase is not ("battle" or "message" or "member_selection" or "skill_learning"))
            Report("この場面の操作は準備中です。", InfoBarSeverity.Warning, onceKey: "phase:" + phase);
        if (!_busy) FocusCurrentAction();
    }

    private void FocusCurrentAction()
    {
        if (_waitingForScenario)
            (_effectBoosterContinue.Visibility == Visibility.Visible ? _effectBoosterContinue : _leave)
                .Focus(FocusState.Programmatic);
        else if (_choices.Children.FirstOrDefault() is Button choice)
        {
            // Focus the list, not a default answer. A deliberate pointer hover
            // or keyboard navigation onto a choice will show its highlight.
            Control target = ClassicLayout ? choice : _choiceScroll;
            if (!target.Focus(FocusState.Programmatic))
                DispatcherQueue.TryEnqueue(() =>
                {
                    if (!_busy && _closing is null && _choices.Children.FirstOrDefault() == choice)
                        target.Focus(FocusState.Programmatic);
                });
        }
        else if (_battle.Visibility == Visibility.Visible) _battle.FocusCurrentAction();
        else if (_camping) _camp.Focus(FocusState.Programmatic);
        else if (_positionedHost.Visibility == Visibility.Visible &&
            (FocusManager.FindFirstFocusableElement(_positionedCards) ??
             FocusManager.FindFirstFocusableElement(_frontCards)) is Control positioned)
            positioned.Focus(FocusState.Programmatic);
        else if (_area.Visibility == Visibility.Visible && FocusManager.FindFirstFocusableElement(_areaRows) is Control card)
            card.Focus(FocusState.Programmatic);
    }

    private static bool IsDown(VirtualKey key) =>
        (InputKeyboardSource.GetKeyStateForCurrentThread(key) & CoreVirtualKeyStates.Down) != 0;

    private static bool CtrlDown() => IsDown(VirtualKey.Control) ||
        IsDown(VirtualKey.LeftControl) || IsDown(VirtualKey.RightControl);

    private static bool OtherModifierDown() => IsDown(VirtualKey.Shift) || IsDown(VirtualKey.Menu) ||
        IsDown(VirtualKey.LeftWindows) || IsDown(VirtualKey.RightWindows);

    private static bool IsCtrl(VirtualKey key) =>
        key is VirtualKey.Control or VirtualKey.LeftControl or VirtualKey.RightControl;

    private bool GameOverlayOpen => DetailInspector.IsOpen(this) || _overlayOpen || _panel.Visibility == Visibility.Visible ||
        XamlRoot is not { } root ||
        VisualTreeHelper.GetOpenPopupsForXamlRoot(root).Any(popup => popup.IsOpen && popup.Child is not ToolTip);

    private bool KeyboardBlocked => !_active || _disconnected || _closing is not null || GameOverlayOpen;

    private static bool IsEditing(DependencyObject? source) =>
        source?.FindAscendantOrSelf<DependencyObject>(static node =>
            node is TextBox or RichEditBox or PasswordBox or ComboBox or ListViewBase) is not null;

    private void OnAdventureKeyDown(object sender, KeyRoutedEventArgs args)
    {
        if (_returnPlaying)
        {
            if (args.Key is VirtualKey.Enter or VirtualKey.Space || IsCtrl(args.Key))
            {
                args.Handled = true;
                if (!args.KeyStatus.WasKeyDown) AcknowledgeReturn();
            }
            return;
        }
        if (_menuPlayback is not null && (IsCtrl(args.Key) || args.Key is VirtualKey.Space or VirtualKey.Escape))
        {
            _menuPlayback.Cancel();
            args.Handled = true;
            return;
        }
        if (_captureSpace && args.Key == VirtualKey.Space) { args.Handled = true; return; }
        if (OtherModifierDown()) { CancelControlAdvanceForShortcut(); return; }
        if (KeyboardBlocked || IsEditing(args.OriginalSource as DependencyObject)) return;
        bool repeat = args.KeyStatus.WasKeyDown;
        if (IsCtrl(args.Key))
        {
            if (!repeat && !_busy && _autoAdvanceMessage is not null)
            {
                _controlTapPending = true;
                _holdCtrl.Interval = TimeSpan.FromMilliseconds(250);
                _holdCtrl.Start();
            }
            return;
        }
        if (_engine.DebugEnvironmentId is not null && CtrlDown() &&
            args.Key is VirtualKey.S or VirtualKey.R or VirtualKey.L)
        {
            CancelControlAdvanceForShortcut();
            args.Handled = true;
            if (repeat || _busy || _waitingForScenario || _fieldTarget is not null) return;
            if (args.Key == VirtualKey.L) OpenTrace();
            else if (args.Key == VirtualKey.S && _canSave) _ = OpenDebugCheckpointsAsync("save");
            else if (args.Key == VirtualKey.R && _returnPoint is not null) _ = OpenDebugCheckpointsAsync("restore");
            return;
        }
        if (CtrlDown() || _busy) return;
        switch (args.Key)
        {
            case VirtualKey.F5:
                args.Handled = true;
                if (!repeat) _ = ShowLogAsync();
                break;
            case VirtualKey.Space when _effectBoosterRequiresClick:
                // The focused transparent scene action handles Space normally;
                // do not start an underlying battle round during a click wait.
                break;
            case VirtualKey.Down or VirtualKey.Right or VirtualKey.Up or VirtualKey.Left
                when !ClassicLayout && ReferenceEquals(args.OriginalSource, _choiceScroll):
                // Begin explicit navigation from the neutral list focus.
                var available = _choices.Children.OfType<Button>().Where(choice => choice.IsEnabled);
                var next = args.Key is VirtualKey.Up or VirtualKey.Left ? available.LastOrDefault() : available.FirstOrDefault();
                if (next is not null)
                {
                    args.Handled = true;
                    next.Focus(FocusState.Keyboard);
                    next.StartBringIntoView();
                }
                break;
            case VirtualKey.Enter when _messageChoice && _advanceMessage is not null &&
                ReferenceEquals(args.OriginalSource, _choiceScroll):
                args.Handled = true;
                if (!repeat) _advanceMessage();
                break;
            case VirtualKey.Space when _messageChoice:
                var source = args.OriginalSource as DependencyObject;
                if (_advanceMessage is null && !PadNavigation.Within(source, _choices)) break;
                if (_advanceMessage is not null && source is ButtonBase && !PadNavigation.Within(source, _choices)) break;
                args.Handled = _captureSpace = true;
                if (!repeat) _advanceMessage?.Invoke();
                break;
            case VirtualKey.Space when _battle.IsRoundToggleSource(args.OriginalSource as DependencyObject):
                break; // Let the focused button open or close the display.
            case VirtualKey.Space:
                // Consume this press through key-up so holding Space cannot also advance the round's dialogue.
                if (!repeat && _battle.TryStartRoundFromKeyboard()) args.Handled = _captureSpace = true;
                break;
            case VirtualKey.R:
                if (!repeat && _battle.TryStartRoundFromKeyboard()) args.Handled = true;
                break;
            case VirtualKey.Escape:
                if (!repeat && (CancelFieldTarget() || _battle.TryCancelTarget())) args.Handled = true;
                else if (!repeat && CanUseSkinBackground)
                {
                    args.Handled = true;
                    RunInput(new JsonObject { ["command"] = "skin_background" });
                }
                break;
        }
    }

    private void OnAdventureKeyUp(object sender, KeyRoutedEventArgs args)
    {
        if (IsCtrl(args.Key))
        {
            bool tap = _controlTapPending;
            CancelControlAdvanceForShortcut();
            if (tap && !OtherModifierDown() && !KeyboardBlocked && !_busy &&
                !IsEditing(args.OriginalSource as DependencyObject)) _autoAdvanceMessage?.Invoke();
        }
        if (args.Key == VirtualKey.Space && _captureSpace)
        {
            _captureSpace = false;
            args.Handled = true;
        }
    }

    private void TickCtrlAdvance()
    {
        if (!CtrlDown() || OtherModifierDown() || KeyboardBlocked ||
            IsEditing(XamlRoot is { } root ? FocusManager.GetFocusedElement(root) as DependencyObject : null))
        {
            CancelControlAdvanceForShortcut();
            return;
        }
        if (_busy) return;
        _controlTapPending = false;
        _holdCtrl.Interval = TimeSpan.FromMilliseconds(145);
        if (_autoAdvanceMessage is { } advance) advance();
        else _holdCtrl.Stop();
    }

    private async void OpenLogFromWheel(object sender, PointerRoutedEventArgs args)
    {
        if (_busy || KeyboardBlocked || _dialog.Visibility != Visibility.Visible ||
            Math.Max(_messageScroll.VerticalOffset, _messageScrollTarget) > 1 ||
            args.GetCurrentPoint(_scene).Properties is not { MouseWheelDelta: > 0, IsHorizontalMouseWheel: false })
            return;
        for (var source = args.OriginalSource as DependencyObject; source is not null && source != _viewport;
            source = VisualTreeHelper.GetParent(source))
            if (source is ScrollBar or ListViewBase || source is ScrollViewer scroll && scroll != _messageScroll)
                return;
        args.Handled = true;
        await ShowLogAsync();
    }

    private async Task WithOverlayAsync(Func<Task> action)
    {
        if (_overlayOpen || _closing is not null) return;
        CancelControlAdvanceForShortcut();
        _captureSpace = false;
        _overlayOpen = true;
        try { await action(); }
        finally { _overlayOpen = false; TryQueueNumericRefresh(); }
    }

    private async Task ShowLogAsync()
    {
        if (!_busy && _active && _closing is null && XamlRoot is not null)
            await WithOverlayAsync(() => _log.ShowAsync(this, _dialog));
    }

    private void SetPartyVisible(bool visible, bool immediate)
    {
        if (visible == _partyVisible && (!immediate || _partyMotion is null)) return;
        _partyVisible = visible;
        _party.IsHitTestVisible = visible;

        bool wasDisplayed = _party.Visibility == Visibility.Visible;
        double startOffset = wasDisplayed ? _partyMotionOffset.Y : 24;
        double startOpacity = wasDisplayed ? _party.Opacity : 0;
        _partyMotion?.Stop();
        _partyMotion = null;

        // Battle draws its own party, so never move a duplicate through that screen.
        if (immediate || _party.Children.Count == 0 || !CardMotion.Enabled)
        {
            _party.Visibility = visible ? Visibility.Visible : Visibility.Collapsed;
            return;
        }

        _party.Visibility = Visibility.Visible;
        var motion = CardMotion.SlideParty(_party, _partyMotionOffset, startOffset, startOpacity, visible);
        _partyMotion = motion;
        motion.Completed += (_, _) =>
        {
            if (!ReferenceEquals(_partyMotion, motion)) return;
            _partyMotion = null;
            if (!visible) _party.Visibility = Visibility.Collapsed;
        };
        motion.Begin();
    }

    private static (int Id, string Label, string? ImagePath) AreaCardKey(JsonObject item) =>
        new TableCard(item).RequiredKey;

    private async Task DisplayAreaAsync(JsonArray? cards, CancellationToken cancellation, bool animateNew = true, bool dialogueScenery = false)
    {
        var display = new List<Viewbox>();
        var positioned = new List<(int Layer, int Id, Viewbox View)>();
        var current = new HashSet<(int Id, string Label, string? ImagePath)>();
        var newlyVisible = new List<Viewbox>();
        _fieldMenuButtons.Clear();
        bool atTable = _inArea && !_camping;
        if (cards is not null)
        {
            foreach (var item in cards.OfType<JsonObject>())
            {
                var tableCard = new TableCard(item);
                var key = tableCard.RequiredKey;
                var (id, label, _) = key;
                var source = await ReadCardImageAsync(item);
                cancellation.ThrowIfCancellationRequested();
                var art = TableCardArt(source, battlefield: false, withMargin: true);
                bool large = item["large_menu"]?.GetValue<bool>() == true;
                Grid card;
                if (dialogueScenery) card = new CardFace(label, art, portrait: large).Frame();
                else
                {
                    card = CardFace.Command(label, "", _waitingForScenario ? null : () => OnFieldMenu(id), out var button, art, large: large);
                    _fieldMenuButtons[id] = button;
                    if (_skinSystem || _skinDeparture) AutomationProperties.SetAutomationId(button, $"SkinSystemCard{id}");
                    // System focus adorners paint above the scene, leaking the
                    // hidden authored hit regions. Keep CardFace's own keyboard
                    // focus outline inside the card's actual layer instead.
                    if (_wsn && HasLayeredCells) button.UseSystemFocusVisuals = false;
                }
                var view = new Viewbox { Child = card, StretchDirection = StretchDirection.DownOnly,
                    IsHitTestVisible = !dialogueScenery };
                if (atTable || dialogueScenery)
                {
                    current.Add(key);
                    if (animateNew && !_visibleAreaCards.Contains(key)) newlyVisible.Add(view);
                }
                // Classic and WSN can omit coordinates for automatic placement.
                var position = tableCard.Position;
                double percentage = position.HasValue ? tableCard.LivePercentage : 100;
                view.Width = (large ? 95 : TableCardWidth) * percentage / 100;
                view.Height = (large ? 130 : TableCardHeight) * percentage / 100;
                if (position.HasValue)
                {
                    view.StretchDirection = StretchDirection.Both;
                    Place(view, position.Value);
                    positioned.Add((tableCard.Layer, id, view));
                }
                else display.Add(view);
            }
        }
        foreach (var tile in _positionedTiles)
        {
            _positionedCards.Children.Remove(tile);
            _frontCards.Children.Remove(tile);
        }
        _positionedTiles.Clear();
        foreach (var (layer, _, view) in positioned.OrderBy(c => c.Layer).ThenBy(c => c.Id))
        {
            if (_wsn) Canvas.SetZIndex(view, SceneLayerZ(layer, card: true));
            (layer > PartyLayer ? _frontCards : _positionedCards).Children.Add(view);
            _positionedTiles.Add(view);
        }
        ArrangeAreaCards(display);
        _area.ChangeView(null, 0, null, true);
        // A positioned dialogue table is visible but not interactive. Track
        // actual visibility so newly revealed scenery deals once and resuming
        // or returning to the table doesn't re-deal it.
        if (atTable || dialogueScenery)
        {
            _visibleAreaCards = current;
            CardMotion.Deal(newlyVisible);
        }
    }

    private void ArrangeAreaCards(List<Viewbox> cards)
    {
        _areaRows.Children.Clear();
        if (cards.Count == 0) return;

        // Match RE AutoLayout::Menu on the logical table. Only the scene scales
        // with the window. Extra rows remain scrollable for oversized groups.
        double width = cards.Max(card => card.Width);
        double height = cards.Max(card => card.Height);
        int capacity = (int)((SceneWidth + TableGap) / (width + TableGap));
        int rows = cards.Count <= 6 ? 1 : Math.Max(2, (cards.Count + capacity - 1) / capacity);
        double top = rows == 1 ? Math.Floor((285 - height) / 2) - 2 :
            rows == 2 ? Math.Floor((285 - 2 * height - 10) / 2) : 0;
        _area.Margin = new Thickness(0, top, 0, 0);
        int offset = 0;
        for (int i = 0; i < rows; i++)
        {
            int count = cards.Count / rows + (i < cards.Count % rows ? 1 : 0);
            double left = Math.Floor((SceneWidth + TableGap - count * (width + TableGap)) / 2);
            var row = new StackPanel { Orientation = Orientation.Horizontal, Spacing = TableGap,
                Margin = new Thickness(left, 0, 0, 0) };
            for (int j = 0; j < count; j++)
            {
                var card = cards[offset++];
                card.Margin = new Thickness(width - card.Width, height - card.Height, 0, 0);
                row.Children.Add(card);
            }
            _areaRows.Children.Add(row);
        }
    }

    private async Task<ImageSource?> ReadCardImageAsync(JsonObject card, bool portrait = false, int initialScale = 1)
    {
        try
        {
            if (card["image_layers"] is JsonArray { Count: > 0 } layers &&
                await ScenarioImageLayers.ComposeAsync(layers, portrait, ReadLayerPartyPortraitAsync, initialScale) is { } composite)
                return composite;
            string? asset = String(card["image_path"]);
            var embedded = EmbeddedImage(card["image"]);
            if (embedded is null && IsEffectBoosterAlias(asset))
                return await ReadEffectBoosterAsync(asset!, mask: false, _lifetime.Token);
            using Stream? stream = embedded ?? await OpenScenarioMaterialAsync(asset, _lifetime.Token);
            if (stream is null) return null;
            return await ScenarioImages.ReadCardArtAsync(stream, 264, preservePixelSize: true, cardMask: true);
        }
        catch (Exception error) when (error is not EngineDisconnectedException &&
            (error is IOException or UnauthorizedAccessException or System.Runtime.InteropServices.COMException
            or ArgumentException or InvalidOperationException or FormatException))
        {
            System.Diagnostics.Trace.TraceWarning("Could not load adventure card art: {0}", error.Message);
            return null;
        }
    }

    private async Task<ImageSource?> ReadLayerPartyPortraitAsync(int slot)
    {
        if (_inn.MemberPortraits.ElementAtOrDefault(slot) is not { Length: > 0 } portrait) return null;
        try
        {
            using var file = File.OpenRead(RegistrationScreen.PortraitFile(portrait));
            return await PortraitImages.ReadAsync(file);
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or System.Runtime.InteropServices.COMException
            or ArgumentException or InvalidOperationException)
        {
            System.Diagnostics.Trace.TraceWarning("Could not load a party portrait for a card image layer: {0}", error.Message);
            return null;
        }
    }

    private async Task<ImageSource?> ReadSpeakerPortraitAsync(JsonNode result)
    {
        try
        {
            string? asset = String(result["portrait"]);
            bool nativeSize = IsNativeDialogueArt(result);
            if (result["portrait_layers"] is JsonArray { Count: > 0 } layers)
                return await ScenarioImageLayers.ComposeDialogueAsync(layers, ReadLayerPartyPortraitAsync);
            using var embedded = EmbeddedImage(result["portrait_image"]);
            if (embedded is not null)
                return result["speaker_slot"] is not null
                    ? await PortraitImages.ReadAsync(embedded)
                    : await ScenarioImages.ReadCardArtAsync(embedded, 264, preservePixelSize: nativeSize, cardMask: true);
            if (result["speaker_slot"] is null && IsEffectBoosterAlias(asset))
                return await ReadEffectBoosterAsync(asset!, mask: false, _lifetime.Token);

            // A selected member uses a managed inn portrait, never the original-engine
            // material lookup (which accepts scenario-relative names only).
            if (result["speaker_slot"]?.GetValue<int>() is int slot)
                return await ReadLayerPartyPortraitAsync(slot);
            using Stream? file = await OpenScenarioMaterialAsync(asset, _lifetime.Token);
            if (file is null) return null;
            return await ScenarioImages.ReadCardArtAsync(file, 264, preservePixelSize: nativeSize, cardMask: true);
        }
        catch (Exception error) when (error is not EngineDisconnectedException &&
            (error is IOException or UnauthorizedAccessException or System.Runtime.InteropServices.COMException
            or ArgumentException or InvalidOperationException or FormatException))
        {
            System.Diagnostics.Trace.TraceWarning("Could not load adventure speaker portrait: {0}", error.Message);
            return null;
        }
    }

    private async Task LoadLayersAsync(JsonNode?[] layers, CancellationToken cancellation, JsonNode? snapshot = null)
    {
        var (elements, hasAuthoredBackgroundContent) = await CreateBackgroundLayersAsync(layers, cancellation);
        var blends = elements.Select(x => x.Element).OfType<Image>()
            .Where(x => x.Tag is AdventureColorBlend).ToDictionary(x => ((AdventureColorBlend)x.Tag).Index);
        if (blends.Count != 0 && (snapshot ?? _inspectView) is { } scene)
            await CaptureLogicalStageAsync(scene, cancellation, blends, layers);
        cancellation.ThrowIfCancellationRequested();
        _uniformEffectBackground = await ReadUniformEffectBackgroundAsync(layers, cancellation);
        cancellation.ThrowIfCancellationRequested();
        _hasAuthoredBackgroundContent = hasAuthoredBackgroundContent;
        _background.Children.Clear();
        _foreground.Children.Clear();
        foreach (var (plane, cell) in _layeredCells) plane.Children.Remove(cell);
        _layeredCells.Clear();
        // Classic/NEXT and legacy WSN replies keep their two-plane ordering.
        // WSN field cells above the base layer must share the authored menu
        // plane: e.g. layer 101 covers click cards at 100 but not cards at 102.
        var view = snapshot ?? _inspectView;
        bool layeredField = _wsn && view?["battle"] is null;
        bool layeredBattle = _wsn && view?["battle"]?["auto_arrange"]?.GetValue<bool>() == false;
        var battleCells = new List<(FrameworkElement Element, int Layer)>();
        foreach (var (element, foreground, layer) in elements)
        {
            if (layeredBattle && layer is int battleLayer && battleLayer != 0)
                battleCells.Add((element, battleLayer));
            else if (layeredField && layer is int number && number != 0)
            {
                var plane = number > PartyLayer ? _frontCards : _positionedCards;
                element.IsHitTestVisible = false;
                Canvas.SetZIndex(element, SceneLayerZ(number, card: false));
                plane.Children.Add(element);
                _layeredCells.Add((plane, element));
            }
            else (foreground ? _foreground : _background).Children.Add(element);
        }
        _battle.SetAuthoredCells(battleCells);
        // RefreshCamp will settle the card visibility after the next view.
        // A timeline can load new cells without rebuilding the live table.
        if (_layeredCells.Any(x => x.Plane == _positionedCards)) _positionedHost.Visibility = Visibility.Visible;
        if (_layeredCells.Any(x => x.Plane == _frontCards)) _frontHost.Visibility = Visibility.Visible;
    }

    private async Task<(List<(FrameworkElement Element, bool Foreground, int? Layer)> Elements, bool HasAuthoredContent)>
        CreateBackgroundLayersAsync(JsonNode?[] layers, CancellationToken cancellation, bool reportErrors = true,
            bool requireEffectBooster = false)
    {
        var elements = new List<(FrameworkElement Element, bool Foreground, int? Layer)>();
        bool hasAuthoredBackgroundContent = false;
        var missing = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var invalid = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        for (int index = 0; index < layers.Length; index++)
        {
            var layer = layers[index];
            if (layer is null) continue;
            double width = layer["width"]?.GetValue<double>() ?? SceneWidth;
            double height = layer["height"]?.GetValue<double>() ?? SceneHeight;
            if (!double.IsFinite(width) || !double.IsFinite(height) || width <= 0 || height <= 0) continue;
            if (layer["kind"]?.GetValue<string>() == "color")
            {
                if (CreateColorLayer(layer, index, width, height) is { } color) AddLayer(color, layer);
                continue;
            }
            if (layer["kind"]?.GetValue<string>() == "text")
            {
                if (AdventureBackgroundText.Create(layer, width, height) is { } textCell)
                {
                    AddLayer(textCell, layer);
                    hasAuthoredBackgroundContent = true;
                }
                continue;
            }
            if (_wsn && layer["kind"]?.GetValue<string>() == "party_portrait")
            {
                if (layer["member_slot"] is JsonValue member && member.TryGetValue<int>(out int slot) &&
                    slot >= 0 && slot < _inn.MemberPortraits.Length &&
                    _inn.MemberPortraits[slot] is { Length: > 0 } portrait && width >= 1 && height >= 1)
                {
                    try
                    {
                        // A PCCell selects an inn member; the scenario never supplies a portrait path.
                        var image = await AdventureBackgroundPortrait.CreateAsync(RegistrationScreen.PortraitFile(portrait),
                            width, height, layer["expand"]?.GetValue<bool>() == true,
                            layer["smoothing"]?.GetValue<bool>() != false);
                        cancellation.ThrowIfCancellationRequested();
                        AddLayer(image, layer);
                        hasAuthoredBackgroundContent = true;
                    }
                    catch (Exception error) when (error is IOException or UnauthorizedAccessException or
                        System.Runtime.InteropServices.COMException or ArgumentException or InvalidOperationException)
                    {
                        System.Diagnostics.Trace.TraceWarning("Could not load background portrait for party slot {0}.", slot);
                    }
                }
                continue;
            }
            string? asset = layer["image_path"]?.GetValue<string>();
            var embedded = layer["image_bytes"] as JsonArray;
            bool hasEmbedded = embedded is { Count: > 0 };
            int materialBytes = embedded?.Count ?? 0;
            var variants = ScenarioImageLayers.ReadVariants(layer["image_variants"], ref materialBytes);
            if (variants.Length > 0)
            {
                byte[] primary = embedded is null ? [] : ScenarioImageLayers.ReadBytes(embedded);
                var source = await ScenarioDensityArt.BackgroundAsync(primary, variants, width, height,
                    layer["mask"]?.GetValue<bool>() == true);
                cancellation.ThrowIfCancellationRequested();
                var image = new Image { Width = width, Height = height, Stretch = Stretch.Fill };
                ScenarioDensityArt.SetSource(image, source, adaptive: !requireEffectBooster);
                AddLayer(image, layer);
                continue;
            }
            if (string.IsNullOrWhiteSpace(asset) && !hasEmbedded) continue;
            asset ??= "";
            string extension = Path.GetExtension(asset).ToLowerInvariant();
            if (!hasEmbedded && (extension is ".jpy1" or ".jptx" or ".jpdc" || IsEffectBoosterAlias(asset)))
            {
                var effectImage = await ReadEffectBoosterAsync(asset, layer["mask"]?.GetValue<bool>() == true, cancellation);
                cancellation.ThrowIfCancellationRequested();
                if (effectImage is not null)
                {
                    AddLayer(new Image { Source = effectImage, Width = width, Height = height, Stretch = Stretch.Fill }, layer);
                    hasAuthoredBackgroundContent = true;
                }
                else if (requireEffectBooster)
                    throw new InvalidOperationException("A required EffectBooster stage layer is unavailable.");
                continue;
            }
            try
            {
                using Stream? file = EmbeddedImage(embedded) ?? await OpenScenarioMaterialAsync(asset, cancellation);
                if (file is null)
                {
                    if (reportErrors) missing.Add(asset);
                    continue;
                }
                var source = await ScenarioImages.ReadBackgroundAsync(file, layer["mask"]?.GetValue<bool>() == true);
                cancellation.ThrowIfCancellationRequested();
                AddLayer(new Image { Source = source, Width = width, Height = height, Stretch = Stretch.Fill }, layer);
            }
            catch (Exception error) when (error is not EngineDisconnectedException &&
                (error is IOException or UnauthorizedAccessException or System.Runtime.InteropServices.COMException
                     or ArgumentException or InvalidOperationException or FormatException))
            {
                System.Diagnostics.Trace.TraceWarning("Could not load adventure background: {0}", error.Message);
                if (reportErrors) invalid.Add(asset);
            }
        }
        cancellation.ThrowIfCancellationRequested();
        int missingCount = missing.Count(name => _reportedBackground.Add("missing:" + name));
        int invalidCount = invalid.Count(name => _reportedBackground.Add("invalid:" + name));
        if (missingCount > 0) AddDiagnosticWarning("image_missing",count:missingCount);
        if (invalidCount > 0) AddDiagnosticWarning("image_failed",count:invalidCount);
        if (missingCount > 0)
            Report(missingCount == 1 ? "背景画像のファイルが見つかりません。" : $"背景画像のファイルが{missingCount}件見つかりません。",
                InfoBarSeverity.Warning);
        if (invalidCount > 0)
            Report(invalidCount == 1 ? "背景画像を表示できませんでした。" : $"背景画像を{invalidCount}件表示できませんでした。",
                InfoBarSeverity.Warning);
        return (elements, hasAuthoredBackgroundContent);

        void AddLayer(FrameworkElement element, JsonNode layer)
        {
            Canvas.SetLeft(element, layer["x"]?.GetValue<double>() ?? 0);
            Canvas.SetTop(element, layer["y"]?.GetValue<double>() ?? 0);
            elements.Add((element, layer["foreground"]?.GetValue<bool>() ?? false, Integer(layer["layer"])));
        }
    }

    // Local assets remain available for audio and loose scenario files. Archive
    // resources and original-engine fallback are resolved by CardWirthRE.
    private string? AssetPath(string? relativePath)
    {
        if (_packedScenario || _skinDeparture || !IsRelativeMaterialName(relativePath)) return null;
        try
        {
            string path = Path.GetFullPath(relativePath!, _assetDirectory);
            string[] relative = Path.GetRelativePath(_assetDirectory, path).Split(Path.DirectorySeparatorChar);
            if (relative[0] == ".." || !File.Exists(path)) return null;
            // A scenario-controlled symbolic link or junction cannot extend the
            // selected scenario directory. RE independently validates its roots.
            string current = _assetDirectory;
            foreach (string part in relative)
            {
                current = Path.Combine(current, part);
                if ((File.GetAttributes(current) & FileAttributes.ReparsePoint) != 0) return null;
            }
            return path;
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
        {
            return null;
        }
    }

    internal FrameworkElement NotificationFooter => _footer;

    private void Report(string message, InfoBarSeverity severity, Exception? error = null, string? onceKey = null)
    {
        if (_closing is null) NotificationHost.Report(this, message, severity, error: error, onceKey: onceKey);
    }

    private void ReportAudio(string message, string key)
    {
        AddDiagnosticWarning("audio",message);
        Report(message, InfoBarSeverity.Warning, onceKey: key);
    }
}
