using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json.Nodes;
using System.Threading.Tasks;
using Microsoft.UI.System;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Markup;
using WinUIEx;
using static IWA.LedgerTheme;

namespace IWA;

internal sealed partial class MainWindow : WindowEx
{
    private const int MaxPartySize = 6;
    private const double MinimumLayoutHeight = 640;
    private const string SkinExperimentalNotice = "Pyスキンは試験的機能・部分対応です。";

    private readonly ListView _innList = new() { MaxHeight = 240 };
    private readonly ListView _partyList = new() { MaxHeight = 296 };
    private readonly CenteredEntry _innName = new();
    private readonly ComboBox _skinPicker = PaperSelector("スキン");
    private readonly TextBlock _skinNotice = Text(SkinExperimentalNotice, 15, Muted, role: FontRole.Status);
    private SkinDefinition[] _skinChoices = [];
    private readonly Button _create = Button("作成", primary: true);
    private readonly Button _up = PartyMoveButton("上に移動");
    private readonly Button _down = PartyMoveButton("下に移動", down: true);
    private readonly ProgressBar _progress = new() { Height = 3, IsIndeterminate = true };
    private readonly TextBlock _innEmpty = Text("宿はまだありません。", 18, Muted, role: FontRole.Status);
    private readonly TextBlock _partyHint = Text("", 18, Muted, role: FontRole.Status);
    private readonly TextBlock _partyHeading = Heading("パーティ", 29);
    private List<InnEntry> _inns = [];
    private bool _busy;
    private bool _openingFormation;
    private readonly InnEditing.Coordinator _innEditing = new();
    private string? EditIdFor(string path) => _innEditing.IdFor(path);
    private readonly KeyboardAccelerator _fullScreen = new() { Key = Windows.System.VirtualKey.F11 };
    private readonly CardScreenLayout _layout = new();
    private readonly HeightFitViewport _viewport;
    private readonly DetailInspector _inspector;
    private readonly Border _screenHost = new();
    private readonly Border _statusHost = new();
    private readonly NotificationHost _notifications = new();
    private readonly GameAudio _audio;
    private readonly GamepadSource _gamepad;
    private readonly DiscordActivity _discord = new();
    private ClientSettings _settings = ClientSettings.Load();
    private bool _settingsOpen;
    private Windows.Graphics.RectInt32? _windowedBounds;
    private bool _wasMaximized;

    private void ShowScreen(FrameworkElement screen, InnView? inn = null, bool showStatusBar = true, Border? bottomBar = null)
    {
        RememberPadFocus();
        _gamepad?.BlockHeld();
        _inspector.Close(restoreFocus: false);
        _layout.CardNames.Clear();
        _notifications.SetScreen(screen);
        // Keep the original game canvas's geometry independent of list pages.
        _viewport.SetMinimumHeight(screen is AdventureScreen ? MinimumLayoutHeight : ResponsiveLayout.MinimumPageHeight);
        if (_padUsed && screen is InnScreen innScreen)
        {
            void Restore(object sender, RoutedEventArgs args)
            {
                innScreen.Loaded -= Restore;
                DispatcherQueue.TryEnqueue(() => RestoreInnPadFocus(innScreen));
            }
            innScreen.Loaded += Restore;
        }
        _screenHost.Child = screen;
        if (screen is ScenarioBoard board) board.PadInitialFocus = _padUsed;
        var settingsButton = showStatusBar && bottomBar is null ? StatusBar.SettingsButton(ShowSettingsAsync) : null;
        _padPickerSettings = (screen == _pickerScreen || screen is ScenarioBoard || screen is InformantScreen) && settingsButton is not null ? new PadPrompt(settingsButton, PadAction.Menu) : null;
        _statusHost.Child = showStatusBar
            ? bottomBar ?? StatusBar.Create(null, inn is null ? null : StatusBar.InnBalances(inn), settingsButton!)
            : null;
        UpdatePickerPrompts();
    }

    private FrameworkElement? _pickerScreen;
    private InformantScreen.State? _informantState;
    private string? _informantInn;

    private async Task ShowSettingsAsync()
    {
        if (_settingsOpen || _busy || _layout.XamlRoot is not { } root) return;
        _settingsOpen = true;
        bool previousAutoSave = _settings.InnAutoSave;
        var previousNumeric = NumericDisplay.Mode;
        try
        {
            var result = await SettingsDialog.ShowAsync(_layout, _settings, _audio, _discord.IsAvailable,
                SelectedInn?.View.SupportsInnEditSessions == true,
                _screenHost.Child is TitleScreen || _screenHost.Child == _pickerScreen,
                _screenHost.Child is not AdventureScreen, HasOperationInn);
            _settings = result.Settings;
            NumericDisplay.SetDebug(result.Debug && HasOperationInn);
            var previous = DataFolders.Current;
            CardFace.SetNameStyle(_settings.NameStyle);
            PartyHealthTrack.Apply(_settings.PartyGauge);
            NumericDisplay.Apply(_settings.NumericDisplay);
            EngineConnection.RebootAutoSelection = _settings.RebootAutoSelection;
            DataFolders.Current = DataFolders.Resolve(_settings);
            if (previous.Inns != DataFolders.Current.Inns)
            {
                SetInns([], null);
                if (_screenHost.Child == _pickerScreen) await RunAsync(LoadInnsAsync);
            }
            if (!previousAutoSave && _settings.InnAutoSave && _innEditing.IsActive)
                ShowNotice("宿のオートセーブをオンにしました",
                    "今の作業は保存しません。次に保存するか、宿を閉じた後から有効になります。", InfoBarSeverity.Informational);
            if (previousAutoSave && !_settings.InnAutoSave && SelectedInn is { } current)
            {
                if (_screenHost.Child is AdventureScreen || current.View.HasCheckpoint)
                    ShowNotice("宿のオートセーブをオフにしました",
                        "現在の冒険は元の保存方式で続きます。オフになるのは帰宿後です。", InfoBarSeverity.Informational);
                else if (_screenHost.Child is InnScreen)
                {
                    // Do not allow the open inn to continue using committed storage while OFF is being prepared.
                    _busy = true;
                    _screenHost.Visibility = Visibility.Collapsed;
                    try { await PrepareInnEditingAsync(current); }
                    catch (Exception error)
                    {
                        _settings = _settings with { InnAutoSave = previousAutoSave };
                        try { _settings.Save(); }
                        catch (Exception saveError) when (saveError is IOException or UnauthorizedAccessException)
                        {
                            System.Diagnostics.Trace.TraceWarning("Could not restore previous autosave preference: {0}", saveError);
                        }
                        ShowNotice(L.Get("Error.AutoSaveTitle"), ErrorMessages.Describe(error), InfoBarSeverity.Error, error);
                    }
                    finally { _screenHost.Visibility = Visibility.Visible; _busy = false; UpdateControls(); }
                }
            }
            if (previousNumeric != NumericDisplay.Mode && NumericDisplay.ShowNumbers && SelectedInn is { } selected &&
                (_screenHost.Child is InnScreen || _screenHost.Child == _pickerScreen))
            {
                // The current inn's detail records were read with the previous settings.
                // Read-only; use the active edit session so unsaved adventurers stay visible.
                _busy = true;
                try
                {
                    var view = await EngineClient.GetAsync(selected.Path, EditIdFor(selected.Path));
                    if (SelectedInn?.Path == selected.Path)
                    {
                        ReplaceInn(selected, view, _partyList.SelectedIndex);
                        if (_screenHost.Child is InnScreen currentScreen) currentScreen.RefreshInspectorRecord(view);
                    }
                }
                catch (Exception error)
                {
                    System.Diagnostics.Trace.TraceWarning("Inn numeric details: {0}", error.Message);
                }
                finally { _busy = false; UpdateControls(); }
            }
            if (_screenHost.Child is TitleScreen && _audio.MidiDestination.Id is null && _audio.SoundFont.FallbackNotice is { } midiNotice)
                ShowNotice(midiNotice, InfoBarSeverity.Warning);
            _discord.SetEnabled(_settings.ShareDiscordActivity);
        }
        finally { _settingsOpen = false; }
    }

    private void SaveBattleRoundPreference(bool collapsed)
    {
        _settings = _settings with { BattleRoundCollapsed = collapsed };
        try { _settings.Save(); }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            System.Diagnostics.Trace.TraceWarning("Could not save the battle round preference: {0}", error);
        }
    }

    private void ToggleFullScreen()
    {
        if (AppWindow.Presenter.Kind == AppWindowPresenterKind.FullScreen)
        {
            AppWindow.SetPresenter(AppWindowPresenterKind.Default);
            if (_wasMaximized && AppWindow.Presenter is OverlappedPresenter presenter) presenter.Maximize();
            else if (_windowedBounds is { } bounds) AppWindow.MoveAndResize(bounds);
            return;
        }
        var position = AppWindow.Position;
        var size = AppWindow.Size;
        _windowedBounds = new(position.X, position.Y, size.Width, size.Height);
        _wasMaximized = AppWindow.Presenter is OverlappedPresenter { State: OverlappedPresenterState.Maximized };
        AppWindow.SetPresenter(AppWindowPresenterKind.FullScreen);
    }

    private bool ConfigureWindowPersistence()
    {
        // 非パッケージ版では WinUIEx の保存先をアプリ側で用意する。
        var path = Path.Combine(ClientSettings.DirectoryPath, "window.json");
        var storage = new Dictionary<string, object>();
        try
        {
            if (File.Exists(path) && JsonNode.Parse(File.ReadAllText(path)) is JsonObject saved)
                foreach (var (key, node) in saved)
                    if (node is JsonValue value && value.TryGetValue<string>(out var text))
                        storage[key] = text;
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or System.Text.Json.JsonException)
        {
            System.Diagnostics.Trace.TraceWarning("Could not load window placement: {0}", error);
        }

        WindowManager.PersistenceStorage = storage;
        PersistenceId = "MainWindow";
        // WinUIEx が Closed で通常時の配置を更新した後に、F11 の状態も保存する。
        Closed += (_, _) =>
        {
            if (AppWindow.Presenter.Kind == AppWindowPresenterKind.FullScreen)
                storage["FullScreen"] = "true";
            else
                storage.Remove("FullScreen");
            try
            {
                Directory.CreateDirectory(ClientSettings.DirectoryPath);
                File.WriteAllText(path, System.Text.Json.JsonSerializer.Serialize(storage));
            }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException)
            {
                System.Diagnostics.Trace.TraceWarning("Could not save window placement: {0}", error);
            }
        };
        return storage.GetValueOrDefault("FullScreen") is "true";
    }

    public MainWindow()
    {
        DataFolders.Current = DataFolders.Resolve(_settings);
        CardFace.SetNameStyle(_settings.NameStyle);
        PartyHealthTrack.Apply(_settings.PartyGauge);
        NumericDisplay.Apply(_settings.NumericDisplay);
        NumericDisplay.ResetOperation();
        NumericDisplay.OperationModeChanged += OperationModeChanged;
        Closed += (_, _) => NumericDisplay.OperationModeChanged -= OperationModeChanged;
        EngineConnection.RebootAutoSelection = _settings.RebootAutoSelection;
        ApplyTheme(_settings.ThemeColor, _settings.DarkMode);
        _audio = new GameAudio(DispatcherQueue, _settings.PlaybackVolumes, _settings.MidiSoundFontPath,
            _settings.MidiOutputId is { Length: > 0 } id
                ? new WindowsMidiDestination(id, _settings.MidiOutputName ?? "以前選んだ出力先")
                : WindowsMidiDestination.Internal) { OriginalAudioFolder = _settings.MaterialFolder };
        MinWidth = 480;
        MinHeight = 320;
        this.CenterOnScreen();
        var restoreFullScreen = ConfigureWindowPersistence();
        ConfigureTitleBar();
        var windowIcon = System.IO.Path.Combine(AppContext.BaseDirectory, "REIWA.ico");
        if (System.IO.File.Exists(windowIcon)) AppWindow.SetIcon(windowIcon);
        _fullScreen.Invoked += (_, args) => { ToggleFullScreen(); args.Handled = true; };
        _layout.RequestedTheme = DisplayTheme;
        _layout.RowDefinitions.Add(new RowDefinition());
        _layout.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        _layout.Children.Add(_screenHost);
        _layout.Children.Add(_statusHost);
        _layout.Children.Add(_layout.CardNames);
        _layout.Children.Add(_notifications);
        WindowStateChanged += (_, state) => _notifications.SetMinimized(state == WinUIEx.WindowState.Minimized);
        _layout.AddHandler(UIElement.PointerPressedEvent, new PointerEventHandler((_, _) => _layout.CardNames.Clear()), true);
        Grid.SetRow(_statusHost, 1);
        _layout.KeyboardAcceleratorPlacementMode = KeyboardAcceleratorPlacementMode.Hidden;
        _layout.KeyboardAccelerators.Add(_fullScreen);
        var fullCardName = new KeyboardAccelerator { Key = Windows.System.VirtualKey.F2 };
        fullCardName.Invoked += (_, args) => _layout.CardNames.ShowFullName(args);
        _layout.KeyboardAccelerators.Add(fullCardName);
        _viewport = new HeightFitViewport(_layout, minimumHeight: ResponsiveLayout.MinimumPageHeight);
        _inspector = new DetailInspector(_viewport);
        Content = _inspector;
        _gamepad = new GamepadSource(this, ObserveGamepad, PadDiagnostic, diagnosticMonitor: true);
        void ModalScopeChanged(XamlRoot root)
        {
            if (ReferenceEquals(root, _layout.XamlRoot)) _gamepad.BlockHeld();
        }
        PadModalScope.Changed += ModalScopeChanged;
        _inspector.AddHandler(UIElement.PreviewKeyDownEvent, new KeyEventHandler(PadModalScope.SuppressNativePadKey), true);
        _inspector.AddHandler(UIElement.PreviewKeyDownEvent, new KeyEventHandler(OnOperationShortcut), true);
        _inspector.AddHandler(UIElement.PreviewKeyUpEvent, new KeyEventHandler(PadModalScope.SuppressNativePadKey), true);
        Windows.Foundation.Point? lastPointer = null;
        _inspector.AddHandler(UIElement.PointerMovedEvent, new PointerEventHandler((_, args) =>
        {
            var point = args.GetCurrentPoint(_inspector);
            if (point.PointerDeviceType != Microsoft.UI.Input.PointerDeviceType.Mouse) return;
            var previous = lastPointer;
            lastPointer = point.Position;
            if (previous is { } old && (Math.Abs(old.X - point.Position.X) > 1 || Math.Abs(old.Y - point.Position.Y) > 1))
                ClearPadMode();
        }), true);
        _inspector.AddHandler(UIElement.PointerPressedEvent, new PointerEventHandler((_, _) => { ClearPadMode(); if (_screenHost.Child is ScenarioBoard board) board.PadInitialFocus = false; }), true);
        _inspector.AddHandler(UIElement.PreviewKeyDownEvent, new KeyEventHandler((_, args) =>
        {
            if (!args.Handled) { ClearPadMode(); if (_screenHost.Child is ScenarioBoard board) board.PadInitialFocus = false; }
        }), true);
#if !REIWA_DISTRIBUTION
        StartPadTestDriver();
#endif
        Closed += (_, _) => PadModalScope.Changed -= ModalScopeChanged;
        SystemBackdrop = new Microsoft.UI.Xaml.Media.MicaBackdrop();

        AutomationProperties.SetName(_innList, "宿を選択");
        AutomationProperties.SetName(_innName, "宿の名前");
        AutomationProperties.SetName(_partyList, "パーティの順番");
        AutomationProperties.SetName(_progress, "宿を読み書きしています");
        _innList.SelectionChanged += (_, _) => ShowParty();
        _partyList.SelectionChanged += (_, _) => UpdateControls();
        _partyList.IsTabStop = true;
        PadNavigation.Register(_partyList, () => PadNavigation.Focus(_up.IsEnabled ? _up : _down), "party-list");
        _innName.TextChanged += (_, _) => UpdateControls();
        PadNavigation.Bind(_up, async () => await MoveAndKeepFocusAsync(_up, _down, -1));
        PadNavigation.Bind(_down, async () => await MoveAndKeepFocusAsync(_down, _up, 1));

        StyleList(_innList);
        _innList.ItemContainerStyle.Setters.Add(new Setter(Control.HorizontalContentAlignmentProperty, HorizontalAlignment.Stretch));
        _innList.ItemTemplate = (DataTemplate)XamlReader.Load("""
            <DataTemplate xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation">
                <TextBlock TextWrapping="Wrap"/>
            </DataTemplate>
            """);
        _innList.ContainerContentChanging += (_, args) =>
        {
            if (args.InRecycleQueue) return;
            var entry = (InnEntry)args.Item;
            var label = (TextBlock)args.ItemContainer.ContentTemplateRoot;
            label.Text = entry.View.Name;
            label.FontFamily = _innList.FontFamily;
            label.FontSize = _innList.FontSize;
            label.VerticalAlignment = VerticalAlignment.Center;
            // Match the visible Japanese glyphs to the vertical center of the row.
            label.RenderTransform = new Microsoft.UI.Xaml.Media.TranslateTransform
                { Y = Math.Round(label.FontSize * .215) };
            AutomationProperties.SetName(args.ItemContainer, entry.View.Name);
        };
        StyleList(_partyList);
        StyleEntry(_innName, 20);
        FormSizing.Entry(_innName,"長い宿の名前を入力するための幅");
        var returnToInn = CompactIconButton(Symbol.Back, "宿画面へ戻る");

        var moveControls = new StackPanel
        {
            Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center, Spacing = 4
        };
        moveControls.Children.Add(_up);
        moveControls.Children.Add(_down);
        var partyHeader = NavigationHeader(returnToInn, _partyHeading, moveControls);
        var partyBody = Stack(partyHeader, _partyHint, _partyList);
        var partyPage = new StackPanel();
        partyPage.Children.Add(Page(partyBody));
        _progress.VerticalAlignment = VerticalAlignment.Top;
        _progress.IsHitTestVisible = false;
        var scroll = new PageViewport(Cover(partyPage, width: 750, height: double.PositiveInfinity),
            _statusHost, scroll: true);
        var root = new Grid();
        root.RowDefinitions.Add(new RowDefinition());
        root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        var picker = new Grid();
        var pickBack = CompactIconButton(Symbol.Back, "タイトルに戻る");
        var enter = Button("入る", ButtonRole.Primary);
        enter.MinWidth = 84;
        var sign = ClassicPictures.HasPicture("COMMAND0")
            ? ClassicPictures.Picture("COMMAND0", Microsoft.UI.Composition.CompositionStretch.Uniform) : Icon(Symbol.Home);
        sign.Width = 48;
        sign.Height = 56;
        sign.VerticalAlignment = VerticalAlignment.Top;
        var previewName = Heading("", 22);
        var members = new CommunityToolkit.WinUI.Controls.WrapPanel { HorizontalSpacing = 14, VerticalSpacing = 2 };
        var previewBody = new StackPanel { Spacing = 3 };
        previewBody.Children.Add(Text("選択中の宿", 14, Muted, role: FontRole.Status));
        previewBody.Children.Add(previewName);
        var previewSkin = Text("", 15, Muted, role: FontRole.Status);
        previewBody.Children.Add(previewSkin);
        previewBody.Children.Add(members);
        var details = new Grid { ColumnSpacing = 12, Padding = new Thickness(0, 6, 0, 4) };
        details.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        details.ColumnDefinitions.Add(new ColumnDefinition());
        details.Children.Add(sign);
        details.Children.Add(previewBody);
        Grid.SetColumn(previewBody, 1);
        var manage = CompactIconButton(Symbol.More, "宿の管理");
        StyleButton(manage, ButtonRole.Standard);
        manage.Padding = new Thickness(0);
        manage.MinHeight = ButtonHeight(ButtonRole.Primary);
        var duplicate = new MenuFlyoutItem { Text = "複製", FontFamily = UiFonts.For(FontRole.MenuItem),
            FontSize = UiFonts.Size(FontRole.MenuItem, 17) };
        var delete = new MenuFlyoutItem { Text = "削除…", FontFamily = UiFonts.For(FontRole.MenuItem),
            FontSize = UiFonts.Size(FontRole.MenuItem, 17) };
        var menu = new MenuFlyout();
        var padMenu = _padInnMenu = new PadFlyoutMenu(menu, manage, () => _gamepad.BlockHeld());
        menu.Items.Add(duplicate);
        var changeSkin = new MenuFlyoutItem { Text = "スキンを変更…", FontFamily = UiFonts.For(FontRole.MenuItem),
            FontSize = UiFonts.Size(FontRole.MenuItem, 17) };
        menu.Items.Add(changeSkin);
        padMenu.Bind(changeSkin, async () => await RunAsync(async () =>
        {
            if (SelectedInn is not { } source || source.View.HasCheckpoint) return;
            var catalog = await EngineClient.GetSkinsAsync();
            string type = source.View.Skin?.Type ?? "MedievalFantasy";
            var compatible = catalog.Skins.Where(d => d.Type == type && (d.Id == "Classic" || d.RegistrationAvailable)).ToArray();
            if (compatible.Length == 0) throw new LocalizedException("互換性のあるスキンが見つかりません。");
            var selector = PaperSelector("変更先のスキン", compatible.Select(d => d.Label).ToArray());
            selector.SelectedIndex = Math.Max(0, Array.FindIndex(compatible, d => d.Id == (source.View.Skin?.Id ?? "Classic")));
            selector.HorizontalAlignment = HorizontalAlignment.Stretch;
            var dialog = new CenteredActionDialog { XamlRoot = manage.XamlRoot, Title = "スキンを変更（試験的機能）",
                Content = Stack(Text("同じ世界観タイプのスキンのみ変更できます。キャラクターの能力値や資金は変更しません。", 16),
                    selector, Text("Pyスキン対応は試験的機能です。独自の宿画面やカード性能の一部に対応していますが、原作と異なる動作や未対応のイベントがあります。", 14, Muted)),
                PrimaryButtonText = "変更", CloseButtonText = "キャンセル", DefaultButton = ContentDialogButton.Close };
            if (await dialog.ShowAsync() != ContentDialogResult.Primary || selector.SelectedIndex < 0) return;
            var chosen = compatible[selector.SelectedIndex];
            var changed = await UpdateInnAsync(source.Path, current =>
                EngineClient.SetSkinAsync(current.Path, chosen.Id, current.View.Revision, EditIdFor(current.Path)));
            ReplaceInn(source, changed, -1);
        }));
        MenuFlyoutItem ExportInnItem(string caption, bool forNext)
        {
            var item = new MenuFlyoutItem { Text = caption, FontFamily = UiFonts.For(FontRole.MenuItem),
                FontSize = UiFonts.Size(FontRole.MenuItem, 17) };
            padMenu.Bind(item, async () => await RunAsync(async () =>
            {
                if (SelectedInn is { } source) await ExportInnAsync(manage.XamlRoot, source, forNext);
            }));
            return item;
        }
        menu.Items.Add(ExportInnItem("Py形式で書き出す…", forNext: false));
        menu.Items.Add(ExportInnItem("NEXT向けに書き出す…", forNext: true));
        menu.Items.Add(new MenuFlyoutSeparator());
        menu.Items.Add(delete);
        manage.Flyout = menu;
        PadNavigation.Register(manage, padMenu.Show);
        padMenu.Bind(duplicate, async () =>
        {
            if (SelectedInn is not { } source) return;
            await RunAsync(async () =>
            {
                string name = source.View.Name + " のコピー";
                for (int i = 2; _inns.Any(entry => entry.View.Name == name); i++)
                    name = $"{source.View.Name} のコピー ({i})";
                string path = Path.Combine(EngineClient.InnDirectory, $"{Guid.NewGuid():N}.json");
                var copy = await UpdateInnAsync(source.Path,
                    _ => EngineClient.DuplicateAsync(source.Path, path, name, source.View.Revision));
                SetInns(_inns.Append(new InnEntry(path, copy)), path);
            });
        });
        padMenu.Bind(delete, async () => await RunAsync(async () =>
        {
            if (SelectedInn is not { } target) return;
            if (target.View.SupportsInnSnapshots && !target.View.SupportsSnapshotDelete)
                throw new LocalizedException("手動セーブを一緒に削除できるエンジンに更新してください。");
            var slots = target.View.SupportsSnapshotDelete ? await EngineClient.ListSnapshotsAsync(target.Path) : null;
            if (slots?.Any(slot => slot.Revision is null) == true)
                throw new LocalizedException("読み取れない手動セーブがあるため、宿を削除できません。");
            string title = $"「{target.View.Name}」を削除しますか？";
            string warning = $"宿の冒険者、パーティ、冒険の記録を削除します。\n手動セーブの削除対象は{slots?.Length ?? 0}件です。\nこの操作は取り消せません。";
            var dialog = new CenteredActionDialog
            {
                XamlRoot = picker.XamlRoot,
                Title = Heading(title, 22),
                Content = Text(warning, 17, Ink, role: FontRole.Dialog),
                PrimaryButtonText = "削除する", CloseButtonText = "キャンセル",
                DefaultButton = ContentDialogButton.Close
            };
            AutomationProperties.SetName(dialog, title);
            if (await dialog.ShowAsync() != ContentDialogResult.Primary) return;
            await UpdateInnAsync(target.Path, _ => EngineClient.DeleteAsync(target.Path, target.View.Revision, slots));
            SetInns(_inns.Where(entry => entry.Path != target.Path), null);
        }));
        var header = NavigationHeader(pickBack, Heading("宿の選択", 26), spacing: 10);
        var createRow = new Grid { ColumnSpacing = 8 };
        createRow.ColumnDefinitions.Add(new ColumnDefinition { MaxWidth=_innName.MaxWidth });
        createRow.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        createRow.Children.Add(_innName);
        createRow.Children.Add(_create);

        Grid.SetColumn(_create, 1);

        _create.VerticalAlignment = VerticalAlignment.Center;

        var newInn = Button("新規", ButtonRole.Standard, accessibleName: "宿を新規作成");
        newInn.MinHeight = ButtonHeight(ButtonRole.Primary);
        newInn.HorizontalAlignment = HorizontalAlignment.Left;
        var selectedActions = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
        selectedActions.Children.Add(manage);
        selectedActions.Children.Add(enter);
        var actions = new Grid { ColumnSpacing = 8 };
        actions.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        actions.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        actions.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        actions.ColumnDefinitions.Add(new ColumnDefinition());
        actions.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        var importInn = Button("取込", ButtonRole.Standard, accessibleName: "宿をインポート");
        importInn.MinHeight = newInn.MinHeight;
        var leftActions = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6, Children = { newInn, importInn } };
        actions.Children.Add(leftActions);
        actions.Children.Add(selectedActions);
        Grid.SetColumn(selectedActions, 2);
        selectedActions.HorizontalAlignment = HorizontalAlignment.Right;
        void FitPickerActions()
        {
            bool compact = !ResponsiveLayout.FitsRow(actions.ActualWidth, 8, leftActions, selectedActions);
            Grid.SetColumn(selectedActions, compact ? 0 : 2);
            Grid.SetColumnSpan(selectedActions, compact ? 3 : 1);
            Grid.SetRow(selectedActions, compact ? 1 : 0);
            actions.RowSpacing = compact ? 8 : 0;
        }
        actions.SizeChanged += (_, _) => FitPickerActions();
        var choices = Stack(_innEmpty, _innList, details, actions);
        choices.Spacing = 8;
        var pickerLoading = new LoadingIndicator { Margin = new Thickness(0, 16, 0, 16) };
        var selection = Stack(header, pickerLoading, choices);
        var createBack = Button("戻る", accessibleName: "宿の選択に戻る");
        var createTitle = Heading("宿の作成");
        createTitle.VerticalAlignment = VerticalAlignment.Center;
        var createHeading = Stack(createBack, createTitle);
        createHeading.Orientation = Orientation.Horizontal;
        var labeledCreateRow = Stack(Text("宿の名前", 17, role: FontRole.FieldLabel), createRow);
        labeledCreateRow.Spacing = 4;
        _skinPicker.HorizontalAlignment = HorizontalAlignment.Stretch;
        FormSizing.Selector(_skinPicker,variableExample:"標準（中世ファンタジーⅠ型）・長いスキン名");
        _skinPicker.DisplayMemberPath = nameof(SkinChoice.Label);
        _skinPicker.ItemsSource = new[] { new SkinChoice(null, "標準（中世ファンタジーⅠ型）") };
        _skinPicker.SelectedIndex = 0;
        var skinDirectory = Button("スキンフォルダーを開く", ButtonRole.Standard);
        skinDirectory.Click += async (_, _) => await RunAsync(async () =>
        {
            Directory.CreateDirectory(DataFolders.Current.Skins);
            await Windows.System.Launcher.LaunchFolderAsync(await Windows.Storage.StorageFolder.GetFolderFromPathAsync(DataFolders.Current.Skins));
        });
        var importSkin = Button("スキンを取り込む…", ButtonRole.Standard);
        importSkin.Click += async (_, _) => await RunAsync(ImportSkinAsync);
        var refreshSkins = Button("再読み込み", ButtonRole.Standard);
        refreshSkins.Click += async (_, _) => await RunAsync(LoadSkinChoicesAsync);
        var skinActions = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
        skinActions.Children.Add(skinDirectory);
        skinActions.Children.Add(refreshSkins);
        skinActions.SizeChanged += (_, args) => skinActions.Orientation =
            ResponsiveLayout.FitsRow(args.NewSize.Width, 8, skinDirectory, refreshSkins) ? Orientation.Horizontal : Orientation.Vertical;
        _skinNotice.TextWrapping = TextWrapping.Wrap;
        var skinHelp = Text("Py形式のZIP・Skin.xml・スキンフォルダーを取り込めます。直接配置した場合は再読み込みしてください。原作と異なる動作や未対応のイベントがあります。",
            15, Muted, role: FontRole.Status);
        skinHelp.TextWrapping = TextWrapping.Wrap;
        var skinManagement = new Expander
        {
            Header = Text("スキンの管理（試験的）", 16, role: FontRole.FieldLabel),
            IsExpanded = false,
            HorizontalAlignment = HorizontalAlignment.Stretch,
            HorizontalContentAlignment = HorizontalAlignment.Stretch,
            Background = PopupPaper,
            BorderBrush = Edge,
            Content = Stack(skinHelp, importSkin, skinActions)
        };
        skinManagement.Resources["ExpanderHeaderBackground"] = CaptionPaper;
        skinManagement.Resources["ExpanderHeaderBorderBrush"] = Edge;
        skinManagement.Resources["ExpanderHeaderBorderPointerOverBrush"] = Edge;
        skinManagement.Resources["ExpanderHeaderBorderPressedBrush"] = AccentText;
        skinManagement.Resources["ToggleButtonBackgroundPointerOver"] = PaperHover;
        skinManagement.Resources["ToggleButtonBackgroundPressed"] = PaperPressed;
        AutomationProperties.SetName(skinManagement, "スキンの管理（試験的）");
        AutomationProperties.SetAutomationId(skinManagement, "InnSkinManagement");
        var creation = Stack(createHeading, labeledCreateRow,
            Text("スキン", 17, role: FontRole.FieldLabel), FormSizing.LeftField(_skinPicker), _skinNotice, skinManagement);
        var pageContent = new Border { Child = selection };
        var paper = Cover(Page(pageContent), width: 760, height: double.PositiveInfinity);
        picker.SizeChanged += (_, args) => _innList.MaxHeight = Math.Clamp(args.NewSize.Height * .50, 132, 900);
        var pickerScroll = ScrollPage(paper);
        picker.Children.Add(new PageViewport(paper, _statusHost, pickerScroll));
        void Preview()
        {
            var inn = SelectedInn?.View;
            details.Visibility = inn is null ? Visibility.Collapsed : Visibility.Visible;
            selectedActions.Visibility = details.Visibility;
            FitPickerActions();
            previewName.Text = inn?.Name ?? "";
            previewSkin.Text = inn?.Skin is { } skin
                ? (skin.Available ? $"{skin.Definition?.Name ?? skin.Id}（{skin.Type}・試験的機能）" : $"{skin.Id}（試験的機能・未導入または読み込み不可）")
                : "";
            previewSkin.Visibility = previewSkin.Text.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
            changeSkin.IsEnabled = inn is { HasCheckpoint: false };
            members.Children.Clear();
            if (inn is null) return;

            string manageName = $"「{inn.Name}」の管理";
            AutomationProperties.SetName(manage, manageName);
            AutomationProperties.SetHelpText(enter, $"「{inn.Name}」に入る");
            if (inn.Members.Length == 0)
                members.Children.Add(Text("パーティは空です", 17, Muted, role: FontRole.Status));
            else
                foreach (string name in inn.Members)
                    members.Children.Add(Text(name, 17, Muted, role: FontRole.Status));
        }
        _innList.SelectionChanged += (_, _) => Preview();
        root.Children.Add(scroll);
        root.Children.Add(picker);
        root.Children.Add(_progress);
        Title = "CardWirth REIWA";
        bool innCamp = false;
        bool closing = false;
        bool openingInn = false;
        bool closingApproved = false;
        Action WithCardSound(Action action) => () =>
        {
            _audio.PlaySystemEffect("Click");
            action();
        };
        void OpenFormation(long? selectedId = null, int selectedSlot = -1, string? confirmation = null, InfoBarSeverity severity = InfoBarSeverity.Success, PartyFormationScreen.RosterState? restore = null)
        {
            if (SelectedInn is not { } inn) return;
            Title = "CardWirth REIWA · パーティ編成";

            async Task UpdateFormation(Func<Task<InnView>> update, int slotAfter,
                Func<InnView, long?> selectAdventurer, string? message, int? slotOnConflict = null)
            {
                var rosterState=(_screenHost.Child as PartyFormationScreen)?.CaptureState();
                InnView view;
                try
                {
                    view = await UpdateInnAsync(inn.Path, _ => update());
                }
                catch (InnConflictException error)
                {
                    OpenFormation(selectedId, slotOnConflict ?? selectedSlot, ErrorMessages.Describe(error), InfoBarSeverity.Error,
                        rosterState is null ? null : rosterState with { InspectorId = null, InspectorSlot = null });
                    return;
                }
                int slot = Math.Min(slotAfter, view.Members.Length - 1);
                ReplaceInn(inn, view, slot);
                OpenFormation(selectAdventurer(view), slot, message, restore:rosterState);
            }

            async Task<bool> ReorderFormation(int slot, int target)
            {
                int[] order = MoveOrder(inn.View.Members.Length, slot, target);
                InnView view;
                try
                {
                    view = await UpdateInnAsync(inn.Path,
                        _ => EngineClient.ReorderAsync(inn.Path, order, inn.View.Revision, EditIdFor(inn.Path)));
                }
                catch (InnConflictException error)
                {
                    OpenFormation(selectedId, slot, ErrorMessages.Describe(error), InfoBarSeverity.Error);
                    return false;
                }
                ReplaceInn(inn, view, target);
                inn = new InnEntry(inn.Path, view);
                ShowNotice("パーティの順番を変更しました。", InfoBarSeverity.Success);
                return true;
            }

            string? couponEditSession = EditIdFor(inn.Path);
            var couponAccess = new CouponEditorAccess(
                (revision, id, slot) => EngineClient.CouponListAsync(inn.Path, revision, id, slot, couponEditSession),
                async (revision, id, slot, modeVersion, edit) =>
                {
                    if (couponEditSession != EditIdFor(inn.Path))
                        throw new InnConflictException("宿の編集中の状態が変わりました。");
                    await UpdateFormation(
                        () => EngineClient.EditCouponAsync(inn.Path, revision, id, slot, modeVersion, edit, couponEditSession),
                        slot, _ => (_screenHost.Child as PartyFormationScreen)?.CaptureState().SelectedId ?? id, "称号を更新しました。");
                    return null; // The formation screen was rebuilt with the current record.
                });

            ShowScreen(new PartyFormationScreen(inn.View, selectedId, selectedSlot,
                OpenInn, OpenRegistration,
                adventurer => UpdateFormation(
                    () => EngineClient.EnlistAsync(inn.Path, adventurer.Id, inn.View.Revision, EditIdFor(inn.Path)),
                    inn.View.Members.Length, _ => null, $"「{adventurer.Name}」をパーティに編入しました。"),
                ReorderFormation,
                slot => UpdateFormation(
                    () => EngineClient.DismissAsync(inn.Path, slot, inn.View.Revision, EditIdFor(inn.Path)),
                    slot, view => view.Adventurers.FirstOrDefault(adventurer =>
                        !inn.View.Adventurers.Any(previous => previous.Id == adventurer.Id))?.Id,
                    $"「{inn.View.Members[slot]}」が待機中の冒険者に戻りました。", slot),
                () => UpdateFormation(
                    () => EngineClient.DissolveAsync(inn.Path, inn.View.Revision, EditIdFor(inn.Path)),
                    -1, _ => null, "パーティを解散しました。"),
                index => UpdateFormation(
                    () => EngineClient.SwitchPartyAsync(inn.Path, index, inn.View.Revision, EditIdFor(inn.Path)),
                    -1, _ => null, index is null ? "別のパーティを編成できます。元のパーティはパーティ切替から呼び出せます。" : "パーティを切り替えました。"),
                () => EngineClient.GetInnInventoryAsync(inn.Path, EditIdFor(inn.Path)),
                id => EngineClient.InspectInnAdventurerAsync(inn.Path, id, EditIdFor(inn.Path)),
                adventurer => UpdateFormation(
                    () => EngineClient.GrowAsync(inn.Path, adventurer.Id, adventurer.Age!.Retiring, inn.View.Revision, EditIdFor(inn.Path)),
                    selectedSlot, _ => adventurer.Age!.Retiring ? null : adventurer.Id,
                    adventurer.Age!.Retiring ? $"「{adventurer.Name}」は永眠しました。" : $"「{adventurer.Name}」の年代を変更しました。"), restore,
                (id, slot, text) => UpdateFormation(
                    () => EngineClient.SetDescriptionAsync(inn.Path, id, slot, text, inn.View.Revision, EditIdFor(inn.Path)),
                    slot, _ => (_screenHost.Child as PartyFormationScreen)?.CaptureState().SelectedId ?? id, "解説を更新しました。"), () => inn.View,
                stopped => UpdateFormation(
                    () => EngineClient.SetLevelupSuspendedAsync(inn.Path, inn.View.Revision, stopped, EditIdFor(inn.Path)),
                    selectedSlot, _ => (_screenHost.Child as PartyFormationScreen)?.CaptureState().SelectedId ?? selectedId, "パーティ設定を更新しました。"), couponEditor: couponAccess,
                saveLevel: (revision, id, slot, level) => UpdateFormation(
                    () => EngineClient.AdjustLevelAsync(inn.Path, id, slot, level, revision, couponEditSession),
                    slot, _ => id ?? selectedId, "レベルを調節しました。")),
                inn.View);
            if (confirmation is not null) ShowNotice(confirmation, severity);
        }
        void OpenRegistration(long? selectedId, int selectedSlot)
        {
            var rosterState=(_screenHost.Child as PartyFormationScreen)?.CaptureState();
            if (SelectedInn is not { } inn) return;
            var skin = inn.View.Skin;
            if (skin is not null && (!skin.Available || (skin.Id != "Classic" && skin.Definition?.RegistrationAvailable != true)))
            {
                ShowNotice("スキンの登録定義を読み込めません", skin.Error ?? "必要なキャラクター登録の定義がありません。", InfoBarSeverity.Warning);
                return;
            }
            Title = "CardWirth REIWA · 冒険者の登録";
            ShowScreen(new RegistrationScreen(() => OpenFormation(selectedId, selectedSlot, restore:rosterState), async draft =>
            {
                InnView view = await UpdateInnAsync(inn.Path,
                    current => EngineClient.RegisterAsync(current.Path, draft, current.View.Revision, EditIdFor(current.Path)));
                ReplaceInn(inn, view, -1);
                OpenFormation(view.Adventurers.LastOrDefault()?.Id, selectedSlot, restore:rosterState);
            }, _statusHost, skin?.Definition, skin?.Parents), inn.View);
        }
        async void OpenFormationFromInn()
        {
            if (_openingFormation || SelectedInn is not { } inn) return;
            var previousScreen = _screenHost.Child;
            _openingFormation = true;
            string? errorMessage = null;
            try
            {
                InnView view = await EngineClient.GetAsync(inn.Path, EditIdFor(inn.Path));
                if (_screenHost.Child == previousScreen) ReplaceInn(inn, view, -1);
            }
            catch (Exception error)
            {
                errorMessage = L.Format("Error.InnReload", ErrorMessages.Describe(error));
            }
            finally
            {
                _openingFormation = false;
            }
            if (_screenHost.Child == previousScreen) OpenFormation(confirmation: errorMessage, severity: InfoBarSeverity.Error);
        }
        void OpenScenarioBoard(ScenarioView? initialWork = null, Action? back = null)
        {
            if (SelectedInn is not { } inn) return;
            Title = "CardWirth REIWA · 貼紙";
            string? startProblem = inn.View.HasCheckpoint ? "この宿には中断中の冒険があります。"
                : inn.View.Members.Length == 0 ? "「パーティ編成」で冒険者を編入してください。" : null;
            string? editId = EditIdFor(inn.Path);
            var board = new ScenarioBoard(back ?? OpenInn, (work, cancellation) => OpenAdventureAsync(inn, work, cancellation),
                startProblem, _statusHost, inn.Path, editId, inn.View, initialWork);
            void VerifyUtilityBoard()
            {
                if (_screenHost.Child != board || SelectedInn?.Path != inn.Path || EditIdFor(inn.Path) != editId)
                    throw new LocalizedException(L.Get("Error.InnReopen"));
            }
            async Task<InnView> RefreshUtilityBoard()
            {
                VerifyUtilityBoard();
                var view = await EngineClient.GetAsync(inn.Path, editId);
                VerifyUtilityBoard();
                ReplaceInn(inn, view, -1);
                inn = new InnEntry(inn.Path, view);
                return view;
            }
            board.ConfigureUtilityRecords(inn.View, RefreshUtilityBoard, async (revision, title, present) =>
            {
                VerifyUtilityBoard();
                try
                {
                    var view = await UpdateInnAsync(inn.Path, _ =>
                        EngineClient.SetUtilityStampAsync(inn.Path, revision, title, present, editId));
                    VerifyUtilityBoard();
                    ReplaceInn(inn, view, -1);
                    inn = new InnEntry(inn.Path, view);
                    return view;
                }
                catch
                {
                    // A lost response may have committed. Read the latest
                    // revision; never automatically repeat the mutation.
                    try { await RefreshUtilityBoard(); }
                    catch { }
                    throw;
                }
            });
            ShowScreen(board, inn.View);
        }

        void OpenInformant(InformantScreen.State? state = null)
        {
            if (SelectedInn is not { } inn) return;
            Title = "CardWirth REIWA · 情報屋";
            if (state is null)
            {
                if (_informantInn == inn.Path) state = _informantState;
                state ??= new();
                // Only the explicit poster return route restores its detail viewport.
                state.PosterReturn = null;
                _informantState = state; _informantInn = inn.Path;
            }
            ShowScreen(new InformantScreen(OpenInn, (work, saved) =>
                OpenScenarioBoard(initialWork: work, back: () => OpenInformant(saved)), _statusHost,
                inn.Path, EditIdFor(inn.Path), inn.View, state), inn.View);
        }

        void OpenGuild()
        {
            if (SelectedInn is not { } inn) return;
            Title = "CardWirth REIWA · 冒険者のギルド";
            ShowScreen(new AdventureGuildScreen(OpenInn, _statusHost), inn.View);
        }

        async Task OpenAdventureAsync(InnEntry inn, ScenarioView? work, CancellationToken cancellation)
        {
            var previous = _screenHost.Child;
            var engine = await EngineConnection.StartAsync(cancellation);
            try
            {
                if (_screenHost.Child != previous)
                {
                    await engine.DisposeAsync();
                    return;
                }
                bool isolated = false, stepAtStart = false;
                if (work is not null && NumericDisplay.Debug && engine.SupportsDebugCheckpoints && _layout.XamlRoot is { } debugRoot)
                {
                    var description=new TextBlock{Text="検証用の宿は現在のパーティを複製し、通常の宿を更新しません。",TextWrapping=TextWrapping.Wrap,FontFamily=UiFonts.For(FontRole.Dialog)};
                    var step=new CheckBox{Content="検証開始時に最初の命令で停止",Visibility=engine.SupportsDebugStepping?Visibility.Visible:Visibility.Collapsed,FontFamily=UiFonts.For(FontRole.Dialog)};
                    Microsoft.UI.Xaml.Automation.AutomationProperties.SetAutomationId(step,"DebugStepAtStart");
                    var choice = await new CenteredActionDialog { XamlRoot = debugRoot, Title = "シナリオを開始",
                        Content = new StackPanel{Spacing=8,Children={description,step}},
                        PrimaryButtonText = "検証する", SecondaryButtonText = "通常プレイ", CloseButtonText = "取消", DefaultButton = ContentDialogButton.Primary }.ShowAsync();
                    if (choice == ContentDialogResult.None) { await engine.DisposeAsync(); return; }
                    isolated = choice == ContentDialogResult.Primary;
                    stepAtStart = isolated && step.IsChecked == true;
                }
                InnView playInn = inn.View;
                if (isolated)
                {
                    var create = new JsonObject { ["command"]="debug_environment", ["debug_action"]="create", ["source_path"]=inn.Path, ["name"]=new string(work!.Name.Where(c=>!char.IsControl(c)).Take(80).ToArray()) };
                    if (EditIdFor(inn.Path) is { } edit) create["edit_id"]=edit;
                    var prepared=await engine.RequestAsync(create,cancellation);
                    playInn=EngineClient.ReadInn(inn.Path,prepared["prepared_inn"]!);
                    if(stepAtStart)await engine.OpenDebugStepperAsync(cancellation);
                }
                var request = new JsonObject { ["command"] = work is null ? "resume" : "start" };
                if (!isolated) request["inn_path"]=inn.Path;
                engine.ConfigurePlayback(request);
                if (NumericDisplay.Debug && engine.HasCapability("debug_trace")) request["debug_trace"] = true;
                if (!isolated) EngineClient.WithEdit(request, EditIdFor(inn.Path));
                if (work is not null)
                {
                    if (work.Format is { } format && !engine.SupportsFormat(format))
                        throw new LocalizedException("このエンジンは選択したシナリオ形式に対応していません。");
                    if (work.IsArchive && !engine.Supports("scenario_documents"))
                        throw new LocalizedException("このエンジンは書庫のままのシナリオに対応していません。");
                    EngineClient.WithScenario(request, work);
                }
                var arrival = await engine.RequestAsync(request, cancellation);
                cancellation.ThrowIfCancellationRequested();
                if (_screenHost.Child != previous)
                {
                    await engine.DisposeAsync();
                    return;
                }
                if (work is null)
                {
                    string scenarioPath = arrival["scenario_path"]?.GetValue<string>()
                        ?? throw new LocalizedException(L.Get("Error.ResumePath"));
                    string format = arrival["scenario_format"]?.GetValue<string>() switch
                    {
                        "Classic" => "Classic",
                        "WSN" => "WSN",
                        "NEXT" => "NEXT",
                        _ => Path.GetExtension(scenarioPath).ToLowerInvariant() is ".xml" or ".wsn" ? "WSN" : "NEXT"
                    };
                    work = new ScenarioView(scenarioPath, arrival["title"]?.GetValue<string>(),
                        null, null, format, null, null, false, false,
                        ArchiveMember: arrival["archive_member"]?.GetValue<string>(), ArchiveRevision: arrival["archive_revision"]?.GetValue<string>());
                }
                NumericDisplay.ExitUtility();
                _audio.StopEffects();
                var adventure = new AdventureScreen(work, playInn, engine, arrival, _audio, ToggleFullScreen,
                    ShowSettingsAsync, () => _settings, SaveBattleRoundPreference,
                    isolated ? _ => { OpenInn(); return Task.CompletedTask; } : disconnected => ReloadAndOpenInnAsync(inn, disconnected), this,
                    resumed: request["command"]?.GetValue<string>() == "resume");
                Title = "CardWirth REIWA · " + (isolated ? "検証中 · " : "") + work.Name;
                ShowScreen(adventure, showStatusBar: false);
                if (!isolated && request["command"]?.GetValue<string>() == "start")
                {
                    try { ScenarioLibrary.RecordPlay(work); }
                    catch (Exception error) when (error is IOException or UnauthorizedAccessException or System.Text.Json.JsonException)
                    {
                        System.Diagnostics.Trace.TraceWarning("Could not save scenario history: {0}", error.Message);
                    }
                }
            }
            catch
            {
                await engine.DisposeAsync();
                throw;
            }
        }

        bool resuming = false;
        async void ResumeAdventure()
        {
            if (_busy || resuming || SelectedInn is not { } inn) return;
            var screen = _screenHost.Child;
            resuming = true;
            bool discard = false;
            try { await OpenAdventureAsync(inn, null, CancellationToken.None); }
            catch (Exception error)
            {
                if (_screenHost.Child == screen && screen.XamlRoot is { } root)
                {
                    var recovery = new CenteredActionDialog
                    {
                        XamlRoot = root, RequestedTheme = DisplayTheme, Background = FooterPaper, BorderBrush = Edge,
                        Title = Text(L.Get("Error.ResumeTitle"), 22, AccentText, role: FontRole.Heading),
                        Content = Text(L.Format("Error.ResumeReason", ErrorMessages.Describe(error)), 16, Ink, role: FontRole.Dialog),
                        SecondaryButtonText = "中断データを破棄…", CloseButtonText = "戻る",
                        DefaultButton = ContentDialogButton.Close
                    };
                    discard = await recovery.ShowAsync() == ContentDialogResult.Secondary;
                }
            }
            finally { resuming = false; }
            if (discard && _screenHost.Child == screen) DiscardSuspendedAdventure();
        }

        async void DiscardSuspendedAdventure()
        {
            if (_busy || resuming || SelectedInn is not { View.HasCheckpoint: true } inn ||
                _layout.XamlRoot is not { } root) return;
            string? editId = EditIdFor(inn.Path);
            _busy = true;
            try
            {
                var confirmation = new CenteredActionDialog
                {
                    XamlRoot = root, RequestedTheme = DisplayTheme, Background = FooterPaper, BorderBrush = Edge,
                    Title = Text("中断した冒険を破棄しますか？", 22, AccentText, role: FontRole.Heading),
                    Content = Text("この冒険は再開できなくなり、出発前の状態に戻ります。宿の手動セーブは変更しません。",
                        16, Ink, role: FontRole.Dialog),
                    PrimaryButtonText = "破棄する", CloseButtonText = "キャンセル", DefaultButton = ContentDialogButton.Close
                };
                if (await confirmation.ShowAsync() != ContentDialogResult.Primary) return;
                var latest = await EngineClient.GetAsync(inn.Path, editId);
                if (!latest.HasCheckpoint || latest.Revision != inn.View.Revision)
                {
                    ReplaceInn(inn, latest, -1);
                    OpenInn();
                    throw new InnConflictException(L.Get("Error.InnChanged"));
                }
                await EngineClient.DiscardAdventureAsync(inn.Path, editId, latest.Revision);
                await ReloadAndOpenInnAsync(inn);
            }
            catch (Exception error)
            {
                ShowNotice(L.Get("Error.DiscardTitle"), ErrorMessages.Describe(error), InfoBarSeverity.Error, error);
            }
            finally { _busy = false; UpdateControls(); }
        }

        void OpenInventory(bool storage = false, int? member = null)
        {
            if (SelectedInn is not { } inn) return;
            Title = "CardWirth REIWA · " + (storage ? "カード置場" : "荷物袋");
            ShowScreen(new InventoryScreen(inn.Path, inn.View, () => ReloadAndOpenInnAsync(inn), storage, EditIdFor(inn.Path),
                heading => Title = "CardWirth REIWA · " + heading, startMember: member), showStatusBar: false);
        }

        async Task EditInnFundsAsync()
        {
            if (SelectedInn is not { } inn || _layout.XamlRoot is not { } root) return;
            var screen = _screenHost.Child;
            var editId = EditIdFor(inn.Path);
            try
            {
                var change = await PartyFundsDialog.ShowAsync(root, inn.View);
                if (change is null || !change.IsCurrent || screen != _screenHost.Child ||
                    SelectedInn?.Path != inn.Path || EditIdFor(inn.Path) != editId) return;
                var view = await UpdateInnAsync(inn.Path, _ => change.SharedMoney is int shared
                    ? EngineClient.SetUtilityFundsAsync(inn.Path, inn.View.Revision, shared, change.Money, editId)
                    : EngineClient.SetPartyMoneyAsync(inn.Path, inn.View.Revision, change.Money, editId));
                ReplaceInn(inn, view, -1);
                OpenInn();
                if (change.IsDirect) ShowNotice("資金を変更しました。", InfoBarSeverity.Success);
            }
            catch (InnConflictException error)
            {
                OpenInn();
                ShowNotice(L.Get("Error.FundsTitle"), ErrorMessages.Describe(error), InfoBarSeverity.Error, error);
            }
            catch (Exception error)
            {
                ShowNotice(L.Get("Error.FundsTitle"), ErrorMessages.Describe(error), InfoBarSeverity.Error, error);
            }
        }

        async Task ReloadAndOpenInnAsync(InnEntry inn, bool reportCheckpoint = false)
        {
            var root = _layout.XamlRoot;
            string? notice = null;
            try
            {
                var view = await EngineClient.GetAsync(inn.Path, EditIdFor(inn.Path));
                ReplaceInn(inn, view, -1);
                if (reportCheckpoint && !view.HasCheckpoint)
                    notice = "この宿に再開できる中断データはありません。";
            }
            catch (Exception error) { notice = L.Format("Error.InnRecordReload", ErrorMessages.Describe(error)); }
            OpenInn();
            if (notice is not null && root is not null)
                await new CenteredActionDialog { XamlRoot = root, Title = "宿の記録", Content = notice,
                    CloseButtonText = "OK", DefaultButton = ContentDialogButton.Close }.ShowAsync();
        }

        async void ShowInnSnapshots() => await ShowInnSnapshotsAsync(() => closing, OpenInn, () => innCamp = false);

        async void LeaveInn()
        {
            if (_busy || openingInn || _settingsOpen) return;
            if (await FinishEditingForExitAsync()) { _informantState = null; _informantInn = null; OpenPicker(); }
        }

        async void OpenAlbum()
        {
            if (_busy || SelectedInn is not { View.SupportsInnAlbum: true } inn) return;
            var from = _screenHost.Child;
            _busy = true;
            try
            {
                var entries = await EngineClient.GetAlbumAsync(inn.Path, EditIdFor(inn.Path));
                if (closing || _screenHost.Child != from) return;
                Title = "CardWirth REIWA · アルバム";
                ShowScreen(new InnAlbumScreen(entries, OpenInn), inn.View);
            }
            catch (Exception error)
            {
                if (!closing && _screenHost.Child == from && _layout.XamlRoot is { } root)
                    ShowNotice(L.Get("Error.AlbumTitle"), ErrorMessages.Describe(error), InfoBarSeverity.Error, error);
            }
            finally { _busy = false; UpdateControls(); }
        }

        bool SkinSystemAvailable(InnView? view)
        {
            if (view is not { HasCheckpoint: false, Skin.Available: true } || view.Skin is not { } skin) return false;
            string root = Path.Combine(DataFolders.Current.Skins, skin.Id);
            if (!File.Exists(Path.Combine(root, "Skin.xml"))) return false;
            return Directory.Exists(Path.Combine(root, "Resource", "Xml", "Yado")) ||
                Directory.Exists(Path.Combine(Path.GetDirectoryName(DataFolders.Current.Skins)!, "SkinBase", "Resource", "Xml", "Yado"));
        }

        async Task HandleSkinCommandAsync(InnEntry inn, JsonObject command)
        {
            string name = command["command"]?.GetValue<string>() ?? "";
            string arg = command["arg"]?.GetValue<string>() ?? "";
            try
            {
                // skin_system_close saved the edit working copy. Refresh its
                // revision before the next normal IWA operation.
                var view = await EngineClient.GetAsync(inn.Path, EditIdFor(inn.Path));
                ReplaceInn(inn, view, -1);
                switch (name, arg)
                {
                    case ("ShowDialog", "ALBUM"): OpenAlbum(); return;
                    case ("ShowDialog", "PARTYEDIT" or "PLAYERSELECT" or "PARTYSELECT"):
                    case ("LoadParty", ""):
                    case ("DissolveParty", ""):
                    case ("ChangeToSpecialArea", "-3"): OpenFormationFromInn(); return;
                    case ("MoveCard", "BACKPACK"):
                    case ("ShowDialog", "BACKPACK"): OpenInventory(); return;
                    case ("MoveCard", "STOREHOUSE"):
                    case ("ShowDialog", "STOREHOUSE"): OpenInventory(storage: true); return;
                    case ("ShowDialog", "SAVE"): ShowInnSnapshots(); return;
                    case ("ShowDialog", "SCENARIOSELECT"):
                    case ("StartScenario", ""): OpenScenarioBoard(); return;
                    case ("ShowDialog", "CLOSE"):
                    case ("Exit", ""):
                        OpenInn();
                        if (_layout.XamlRoot is not { } closeRoot ||
                            await new CenteredActionDialog { XamlRoot = closeRoot, Title = "ゲームを終了しますか？",
                                PrimaryButtonText = "終了", CloseButtonText = "キャンセル",
                                DefaultButton = ContentDialogButton.Close }.ShowAsync() != ContentDialogResult.Primary) return;
                        if (await FinishEditingForExitAsync()) { closingApproved = true; Close(); }
                        return;
                    case ("ShowDialog", "RETURNTITLE"):
                        OpenInn();
                        if (_layout.XamlRoot is not { } titleRoot ||
                            await new CenteredActionDialog { XamlRoot = titleRoot, Title = "タイトルに戻りますか？",
                                PrimaryButtonText = "タイトルに戻る", CloseButtonText = "キャンセル",
                                DefaultButton = ContentDialogButton.Close }.ShowAsync() != ContentDialogResult.Primary) return;
                        if (await FinishEditingForExitAsync()) OpenPicker();
                        return;
                    case ("MoveToTitle", ""):
                        if (await FinishEditingForExitAsync()) OpenPicker(); else OpenInn();
                        return;
                    case ("MoveToYado", ""):
                    case ("Load", ""): OpenInn(); return;
                    default:
                        OpenInn();
                        if (_layout.XamlRoot is { } root)
                            ShowNotice("スキンの操作", $"この操作はまだREIWAに対応していません。{name} {arg}".Trim(), InfoBarSeverity.Warning);
                        return;
                }
            }
            catch (Exception error)
            {
                OpenInn();
                if (_layout.XamlRoot is { } root) ShowNotice("スキンの操作", ErrorMessages.Describe(error), InfoBarSeverity.Error, error);
            }
        }

        async void OpenSkinSystem()
        {
            if (_busy || closing || SelectedInn is not { } inn || !SkinSystemAvailable(inn.View)) return;
            var previous = _screenHost.Child;
            _busy = true;
            EngineConnection? engine = null;
            try
            {
                string path = Path.Combine(DataFolders.Current.Skins, inn.View.Skin!.Id, "Skin.xml");
                engine = await EngineConnection.StartAsync(CancellationToken.None);
                if (_screenHost.Child != previous || closing) return;
                var request = new JsonObject
                {
                    ["command"] = "skin_system_open", ["inn_path"] = inn.Path,
                    ["area_id"] = inn.View.Members.Length > 0 ? 2 : 1,
                };
                engine.ConfigurePlayback(request);
                EngineClient.WithEdit(request, EditIdFor(inn.Path));
                var arrival = await engine.RequestAsync(request, CancellationToken.None);
                if (arrival["skin_system"]?.GetValue<bool>() != true)
                    throw new LocalizedException("スキンの宿画面を開けませんでした。");
                if (_screenHost.Child != previous || closing) return;
                var work = new ScenarioView(path, inn.View.Skin.Definition?.Name ?? inn.View.Skin.Id, null, null, "WSN", null, null, false, false);
                _audio.StopEffects();
                var screen = new AdventureScreen(work, inn.View, engine, arrival, _audio, ToggleFullScreen,
                    ShowSettingsAsync, () => _settings, SaveBattleRoundPreference,
                    _ => ReloadAndOpenInnAsync(inn), this, resumed: false,
                    returnFromSkinCommand: command => HandleSkinCommandAsync(inn, command));
                Title = "CardWirth REIWA · " + work.Name;
                ShowScreen(screen, showStatusBar: false);
                engine = null; // AdventureScreen owns the active connection.
            }
            catch (Exception error)
            {
                if (!closing && _screenHost.Child == previous && _layout.XamlRoot is { } root)
                    ShowNotice("スキンの宿画面", ErrorMessages.Describe(error), InfoBarSeverity.Error, error);
            }
            finally { if (engine is not null) await engine.DisposeAsync(); _busy = false; UpdateControls(); }
        }

        async void OpenInn()
        {
            if (openingInn || closing) return;
            openingInn = true;
            _screenHost.IsHitTestVisible = false;
            try
            {
                if (SelectedInn is { } opening) await PrepareInnEditingAsync(opening);
            }
            catch (Exception error)
            {
                OpenTitle();
                if (_layout.XamlRoot is { } root) ShowNotice(L.Get("Error.EditTitle"), ErrorMessages.Describe(error), InfoBarSeverity.Error, error);
                return;
            }
            finally { openingInn = false; _screenHost.IsHitTestVisible = true; }
            if (closing) return;
            TrackOperationInn(SelectedInn?.Path);
            _audio.SelectSystemSkin(SelectedInn?.View.Skin);
            _audio.PlaySystemMusic("DefInn");
            Title = "CardWirth REIWA · " + (SelectedInn?.View.Name ?? "冒険者の宿");
            CouponEditorAccess? couponAccess = null;
            if (SelectedInn is { } couponInn)
            {
                string? couponSession = EditIdFor(couponInn.Path);
                couponAccess = new(
                    (revision, id, slot) => EngineClient.CouponListAsync(couponInn.Path, revision, id, slot, couponSession),
                    async (revision, id, slot, modeVersion, edit) =>
                    {
                        if (couponSession != EditIdFor(couponInn.Path))
                            throw new InnConflictException("宿の編集中の状態が変わりました。");
                        try
                        {
                            var updated = await UpdateInnAsync(couponInn.Path,
                                _ => EngineClient.EditCouponAsync(couponInn.Path, revision, id, slot, modeVersion, edit, couponSession));
                            ReplaceInn(couponInn, updated, slot);
                            ShowNotice("称号を更新しました。", InfoBarSeverity.Success);
                            return updated;
                        }
                        catch (InnConflictException error)
                        {
                            OpenInn();
                            ShowNotice(L.Get("Error.EditTitle"), ErrorMessages.Describe(error), InfoBarSeverity.Error, error);
                            return null;
                        }
                    });
            }
            var screen = new InnScreen(SelectedInn?.View, innCamp, showCamp => innCamp = showCamp,
                WithCardSound(OpenFormationFromInn), slot => { _audio.PlaySystemEffect("Click"); OpenInventory(member: slot); },
                WithCardSound(() => OpenScenarioBoard()), WithCardSound(() => OpenInformant()),
                WithCardSound(OpenGuild), WithCardSound(() => OpenInventory()), WithCardSound(() => OpenInventory(storage: true)),
                WithCardSound(ResumeAdventure), WithCardSound(LeaveInn),
                WithCardSound(ShowInnSnapshots), ShowSettingsAsync, EditInnFundsAsync,
                SelectedInn?.View.HasCheckpoint == true ? DiscardSuspendedAdventure : null, WithCardSound(OpenAlbum), SelectedInn is { } inspectionInn
                    ? () => EngineClient.GetInnInventoryAsync(inspectionInn.Path, EditIdFor(inspectionInn.Path)) : null,
                SkinSystemAvailable(SelectedInn?.View) ? WithCardSound(OpenSkinSystem) : null,
                SelectedInn is { } editInn ? async (revision, slot, text) =>
                {
                    try
                    {
                        var updated = await UpdateInnAsync(editInn.Path,
                            _ => EngineClient.SetDescriptionAsync(editInn.Path, null, slot, text, revision, EditIdFor(editInn.Path)));
                        ReplaceInn(editInn, updated, slot);
                        ShowNotice("解説を更新しました。", InfoBarSeverity.Success);
                        return updated;
                    }
                    catch (InnConflictException error)
                    {
                        OpenInn();
                        ShowNotice(L.Get("Error.EditTitle"), ErrorMessages.Describe(error), InfoBarSeverity.Error, error);
                        return null;
                    }
                } : null, toggleUtility: ToggleUtilityFromInn, toggleDebug: ToggleDebugFromMenu, couponEditor: couponAccess,
                saveLevel: SelectedInn is { } levelInn ? async (revision, slot, level) =>
                {
                    var updated = await UpdateInnAsync(levelInn.Path,
                        _ => EngineClient.AdjustLevelAsync(levelInn.Path, null, slot, level, revision, EditIdFor(levelInn.Path)));
                    ReplaceInn(levelInn, updated, slot);
                    OpenInn();
                } : null, openDebugCheckpoints: () => _ = OpenDebugEnvironmentsAsync(OpenInn));
            ShowScreen(screen, bottomBar: screen.BottomBar);
        }
        void OpenTitle()
        {
            TrackOperationInn(null);
            _audio.SelectSystemSkin(null);
            _audio.PlaySystemMusic("DefOpen");
            Title = "CardWirth REIWA";
            ShowScreen(new TitleScreen(WithCardSound(OpenPicker), Close, _statusHost));
            if (_audio.MidiDestination.Id is null && _audio.SoundFont.FallbackNotice is { } midiNotice)
                ShowNotice(midiNotice, InfoBarSeverity.Warning);
        }

        async void ApplyStartupSettings()
        {
            if ((_settings.StartFullScreen || restoreFullScreen) && AppWindow.Presenter.Kind != AppWindowPresenterKind.FullScreen)
                ToggleFullScreen();
            if (!_settings.OpenLastInn || _screenHost.Child is not TitleScreen title) return;
            title.LastInnLoading.SetMessage("前回の宿を読み込んでいます…");
            try
            {
                var path = await Task.Run(ReadLastInnPath);
                if (path is null || closing || _screenHost.Child != title) return;
                var view = await EngineClient.GetAsync(path);
                if (closing || _screenHost.Child != title || _settingsOpen || !_settings.OpenLastInn) return;
                SetInns(new[] { new InnEntry(path, view) }, path);
                OpenInn();
            }
            catch (Exception error)
            {
                System.Diagnostics.Trace.TraceWarning("Could not reopen the last inn: {0}", error);
            }
            finally { title.LastInnLoading.SetMessage(null); }
        }
        async Task WithPickerLoadingAsync(string message, Func<Task> work)
        {
            if (_busy) return;
            pickerScroll.IsEnabled = false;
            choices.Visibility = Visibility.Collapsed;
            _progress.Visibility = Visibility.Collapsed;
            pickerLoading.SetMessage(message);
            try { await RunAsync(work); }
            finally
            {
                pickerLoading.SetMessage(null);
                _progress.Visibility = Visibility.Visible;
                Preview();
                choices.Visibility = Visibility.Visible;
                pickerScroll.IsEnabled = true;
            }
            if (!closing && _screenHost.Child == root && picker.Visibility == Visibility.Visible) ShowSelection();
        }
        async void OpenPicker()
        {
            if (_busy) return;
            TrackOperationInn(null);
            _audio.SelectSystemSkin(null);
            _audio.PlaySystemMusic("DefOpen");
            Title = "CardWirth REIWA · 宿の選択";
            pageContent.Child = selection;
            UpdatePickerPrompts();
            scroll.Visibility = Visibility.Collapsed;
            picker.Visibility = Visibility.Visible;
            _pickerScreen = root;
            ShowScreen(root);
            await WithPickerLoadingAsync("宿を読み込んでいます…", LoadInnsAsync);
        }
        void ShowSelection()
        {
            Title = "CardWirth REIWA · 宿の選択";
            pageContent.Child = selection;
            UpdatePickerPrompts();
            _gamepad.BlockHeld();
            if (SelectedInn is null) newInn.Focus(FocusState.Programmatic);
            else if (_padUsed)
                DispatcherQueue.TryEnqueue(() =>
                {
                    if (_padUsed && _screenHost.Child == root && pageContent.Child == selection && !_busy)
                        PadNavigation.Focus(_innList);
                });
            else enter.Focus(FocusState.Programmatic);
        }
        PadNavigation.Bind(importInn, async () => await RunAsync(async () =>
        {
            if (await ImportInnAsync(picker.XamlRoot))
            {
                Preview();
                ShowSelection();
            }
        }));
        PadNavigation.Bind(newInn, async () =>
        {
            if (_busy) return;
            _innName.Text = "";
            skinManagement.IsExpanded = false;
            Title = "CardWirth REIWA · 宿の作成";
            pageContent.Child = creation;
            UpdatePickerPrompts();
            _gamepad.BlockHeld();
            _innName.Focus(FocusState.Programmatic);
            await RunAsync(LoadSkinChoicesAsync);
        });
        PadNavigation.Bind(createBack, () => { if (!_busy) ShowSelection(); });
        PadNavigation.Bind(_create, async () =>
        {
            await RunAsync(async () =>
            {
                await CreateInnAsync();
                ShowSelection();
            });
        });
        PadNavigation.Bind(pickBack, () => { if (!_busy) OpenTitle(); });
        var escape = new Microsoft.UI.Xaml.Input.KeyboardAccelerator { Key = Windows.System.VirtualKey.Escape };
        escape.Invoked += (_, args) => { args.Handled = true; if (_busy) return; if (pageContent.Child == creation) ShowSelection(); else OpenTitle(); };
        _padPickerBack = () =>
        {
            if (_busy) return;
            if (pageContent.Child == creation) ShowSelection(); else OpenTitle();
        };
        _padPickerEnter = enter;
        _padPickerSelecting = () => pageContent.Child == selection && picker.Visibility == Visibility.Visible;
        _padPickerShortcuts = new()
        {
            [PadAction.ToggleCamp] = newInn, [PadAction.Inspect] = importInn, [PadAction.Log] = manage
        };
        _padPickerPrompts =
        [
            new(enter, PadAction.Accept), new(newInn, PadAction.ToggleCamp),
            new(importInn, PadAction.Inspect), new(manage, PadAction.Log),
            new(pickBack, PadAction.Back)
        ];
        _innList.IsTabStop = true;
        PadNavigation.Register(_innList, () => PadNavigation.Activate(enter), "inn-list");
        picker.KeyboardAcceleratorPlacementMode = KeyboardAcceleratorPlacementMode.Hidden;
        picker.KeyboardAccelerators.Add(escape);
        PadNavigation.Bind(enter, async () =>
        {
            if (_busy || SelectedInn is not { } inn) return;
            _audio.PlaySystemEffect("Click");
            innCamp = false;
            await WithPickerLoadingAsync($"「{inn.View.Name}」を開いています…", async () =>
            {
                await RememberInnAsync(inn.Path);
                if (!closing) OpenInn();
            });
        });
        PadNavigation.Bind(returnToInn, () => { if (!_busy) OpenInn(); });

        AppWindow.Closing += async (_, args) =>
        {
            if (closingApproved) return;
            if (_screenHost.Child is AdventureScreen { IsSkinSystem: true })
            {
                args.Cancel = true;
                if (_layout.XamlRoot is { } skinRoot)
                    await new CenteredActionDialog { XamlRoot = skinRoot, Title = "スキンの宿画面を閉じてください",
                        Content = "「通常の宿へ戻る」から変更を保存するか、取り消してから終了してください。", CloseButtonText = "OK",
                        DefaultButton = ContentDialogButton.Close }.ShowAsync();
                return;
            }
            if (!_innEditing.IsActive) return;
            args.Cancel = true;
            if (_busy || openingInn || _settingsOpen) return;
            if (_screenHost.Child is AdventureScreen)
            {
                if (_layout.XamlRoot is { } root)
                    await new CenteredActionDialog { XamlRoot = root, Title = "冒険中の宿は閉じられません",
                        Content = "帰宿するか、冒険を中断してから閉じてください。", CloseButtonText = "OK",
                        DefaultButton = ContentDialogButton.Close }.ShowAsync();
                return;
            }
            if (await FinishEditingForExitAsync())
            {
                closingApproved = true;
                Close();
            }
        };
        Closed += async (_, _) =>
        {
            closing = true;
            _notifications.Clear();
            _innEditing.Dispose();
            _discord.Dispose();
            _audio.Dispose();
            if (_screenHost.Child is AdventureScreen adventure) await adventure.CloseAsync();
        };
        OpenTitle();
        ShowParty();
        _discord.SetEnabled(_settings.ShareDiscordActivity);
        DispatcherQueue.TryEnqueue(ApplyStartupSettings);
    }

    private void ConfigureTitleBar()
    {
        if (!AppWindowTitleBar.IsCustomizationSupported()) return;

        var titleBar = AppWindow.TitleBar;
        var themeSettings = ThemeSettings.CreateForWindowId(AppWindow.Id);
        void UpdateColors()
        {
            if (themeSettings.HighContrast)
            {
                titleBar.ResetToDefault();
                return;
            }

            bool dark = DisplayTheme == ElementTheme.Dark;
            titleBar.BackgroundColor = titleBar.ButtonBackgroundColor = PlainSurface.Color;
            titleBar.ForegroundColor = titleBar.ButtonForegroundColor = Ink.Color;
            titleBar.InactiveBackgroundColor = titleBar.ButtonInactiveBackgroundColor = ColorFromRgb(dark ? 0x403D39u : 0xD8D5CEu);
            titleBar.InactiveForegroundColor = titleBar.ButtonInactiveForegroundColor = ColorFromRgb(dark ? 0xC9C4B9u : 0x625E56u);
            titleBar.ButtonHoverBackgroundColor = Seal.Color;
            titleBar.ButtonPressedBackgroundColor = Seal.Color;
            titleBar.ButtonHoverForegroundColor = titleBar.ButtonPressedForegroundColor = Ivory.Color;
        }

        long colorCallback = PlainSurface.RegisterPropertyChangedCallback(
            Microsoft.UI.Xaml.Media.SolidColorBrush.ColorProperty, (_, _) => UpdateColors());
        long accentCallback = Seal.RegisterPropertyChangedCallback(
            Microsoft.UI.Xaml.Media.SolidColorBrush.ColorProperty, (_, _) => UpdateColors());
        bool closed = false;
        void ContrastChanged(ThemeSettings sender, object args) => DispatcherQueue.TryEnqueue(() =>
        {
            if (!closed) UpdateColors();
        });
        themeSettings.Changed += ContrastChanged;
        Closed += (_, _) =>
        {
            closed = true;
            PlainSurface.UnregisterPropertyChangedCallback(Microsoft.UI.Xaml.Media.SolidColorBrush.ColorProperty, colorCallback);
            Seal.UnregisterPropertyChangedCallback(Microsoft.UI.Xaml.Media.SolidColorBrush.ColorProperty, accentCallback);
            themeSettings.Changed -= ContrastChanged;
        };
        UpdateColors();
    }

    private static string LastInnFile => Path.Combine(EngineClient.InnDirectory, "last-inn.txt");

    private static async Task RememberInnAsync(string path)
    {
        try { await Task.Run(() => File.WriteAllText(LastInnFile, Path.GetFileName(path))); }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException) { }
    }

    private static string? ReadLastInnPath()
    {
        if (!File.Exists(LastInnFile)) return null;
        try
        {
            string name = Path.GetFileName(File.ReadAllText(LastInnFile));
            return name.EndsWith(".json", StringComparison.OrdinalIgnoreCase)
                ? Path.Combine(EngineClient.InnDirectory, name) : null;
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException) { return null; }
    }

    private InnEntry? SelectedInn => _innList.SelectedItem as InnEntry;

    private async Task LoadInnsAsync()
    {
        // Show a connection incompatibility even with no existing inns.
        await using (var connection = await EngineConnection.StartAsync(CancellationToken.None)) { }
        string? previousPath = SelectedInn?.Path;
        int previousSlot = _partyList.SelectedIndex;
        var (lastPath, loaded, failures) = await Task.Run(async () =>
        {
            string? preferred = previousPath ?? ReadLastInnPath();
            string directory = EngineClient.InnDirectory;
            Directory.CreateDirectory(directory);
            var entries = new List<InnEntry>();
            var failed = new List<string>();
            foreach (string path in Directory.EnumerateFiles(directory, "*.json"))
            {
                try { entries.Add(new InnEntry(path, await EngineClient.GetAsync(path))); }
                catch (Exception error) { failed.Add(L.Format("Error.InnFile", Path.GetFileName(path), ErrorMessages.Describe(error))); }
            }
            return (preferred, entries, failed);
        });

        if (loaded.Count > 0 || failures.Count == 0)
        {
            SetInns(loaded, lastPath);
            if (SelectedInn?.Path == lastPath && lastPath is not null)
            {
                _partyList.SelectedIndex = Math.Min(previousSlot, _partyList.Items.Count - 1);
            }
        }

        if (failures.Count > 0)
        {
            ShowNotice(L.Get("Error.InnLoadTitle"), failures[0], InfoBarSeverity.Warning);
        }
    }

    private async Task PrepareInnEditingAsync(InnEntry inn)
    {
        var working = await _innEditing.PrepareAsync(inn.Path, inn.View, _settings.InnAutoSave);
        if (working is not null) ReplaceInn(inn, working, -1);
    }

    private async Task<bool> FinishEditingForExitAsync(bool ownedBusy = false)
    {
        if (!_innEditing.IsActive) return true;
        if ((_busy && !ownedBusy) || _layout.XamlRoot is not { } root) return false;
        _busy = true;
        try
        {
            return await _innEditing.FinishAsync(async () => (await InnEditing.AskToCloseAsync(root)) switch
            {
                ContentDialogResult.Primary => InnEditing.ExitChoice.Save,
                ContentDialogResult.Secondary => InnEditing.ExitChoice.Discard,
                _ => InnEditing.ExitChoice.Cancel
            }, async (path, saved) =>
            {
                if (SelectedInn is { } inn && inn.Path == path)
                    ReplaceInn(inn, saved ?? await EngineClient.GetAsync(inn.Path), -1);
            });
        }
        catch (Exception error)
        {
            await InnSnapshotScreen.ShowErrorAsync(root, error);
            return false;
        }
        finally { _busy = ownedBusy; UpdateControls(); }
    }

    private async Task LoadSkinChoicesAsync()
    {
        var current = (_skinPicker.SelectedItem as SkinChoice)?.Id;
        var catalog = await EngineClient.GetSkinsAsync();
        _skinChoices = catalog.Skins.Where(d => d.RegistrationAvailable).ToArray();
        var choices = new[] { new SkinChoice(null, "標準（中世ファンタジーⅠ型）") }
            .Concat(_skinChoices.Select(d => new SkinChoice(d.Id, $"{d.Label}　初期資金 {d.InitialCash}sp　試験的"))).ToArray();
        _skinPicker.ItemsSource = choices;
        _skinPicker.SelectedIndex = Math.Max(0, Array.FindIndex(choices, c => c.Id == current));
        _skinNotice.Text = SkinExperimentalNotice
            + (catalog.Errors.Length > 0 ? $"\n読み込めないスキン: {string.Join("、", catalog.Errors.Take(3))}" : "");
    }

    private async Task ImportSkinAsync()
    {
        if (_layout.XamlRoot is not { } root) return;
        var entry = new CenteredEntry { PlaceholderText = "ZIP・Skin.xml・フォルダーのパス",
            FontFamily = UiFonts.For(FontRole.Input), AlignMinchoEntry = true };
        ApplyEntryPalette(entry);
        FormSizing.Entry(entry,@"C:\Users\Player\Documents\CardWirthPy\Data\Skin\長いスキン名");
        AutomationProperties.SetName(entry, "取り込み元のパス");
        var files = Button("ZIP・Skin.xmlを選ぶ", ButtonRole.Standard);
        files.Click += async (_, _) =>
        {
            try
            {
                var picker = new Windows.Storage.Pickers.FileOpenPicker { SuggestedStartLocation = Windows.Storage.Pickers.PickerLocationId.DocumentsLibrary };
                picker.FileTypeFilter.Add(".zip"); picker.FileTypeFilter.Add(".xml");
                WinRT.Interop.InitializeWithWindow.Initialize(picker, WinRT.Interop.WindowNative.GetWindowHandle(this));
                if (await picker.PickSingleFileAsync() is { } file) entry.Text = file.Path;
            }
            catch (Exception error) { _skinNotice.Text = SkinExperimentalNotice + "\n" + ErrorMessages.Describe(error); }
        };
        var folders = Button("フォルダーを選ぶ", ButtonRole.Standard);
        folders.Click += async (_, _) =>
        {
            try
            {
                var picker = new Windows.Storage.Pickers.FolderPicker { SuggestedStartLocation = Windows.Storage.Pickers.PickerLocationId.DocumentsLibrary };
                picker.FileTypeFilter.Add("*");
                WinRT.Interop.InitializeWithWindow.Initialize(picker, WinRT.Interop.WindowNative.GetWindowHandle(this));
                if (await picker.PickSingleFolderAsync() is { } folder) entry.Text = folder.Path;
            }
            catch (Exception error) { _skinNotice.Text = SkinExperimentalNotice + "\n" + ErrorMessages.Describe(error); }
        };
        var choices = new StackPanel { Spacing = 8 };
        choices.Children.Add(Text("CardWirthPy用のZIP、Skin.xml、またはスキンフォルダーを指定します。試験的機能です。既存のスキンは上書きしません。", 16));
        choices.Children.Add(entry);
        choices.Children.Add(files);
        choices.Children.Add(folders);
        var dialog = new CenteredActionDialog
        {
            XamlRoot = root, Title = "スキンの取り込み", Content = choices,
            PrimaryButtonText = "内容を確認", CloseButtonText = "キャンセル", DefaultButton = ContentDialogButton.Primary,
            IsPrimaryButtonEnabled = false
        };
        entry.TextChanged += (_, _) => dialog.IsPrimaryButtonEnabled = !string.IsNullOrWhiteSpace(entry.Text);
        if (await dialog.ShowAsync() != ContentDialogResult.Primary) return;
        string path = entry.Text.Trim().Trim('"');
        var preview = await EngineClient.InspectSkinImportAsync(path);
        var confirm = await new CenteredActionDialog
        {
            XamlRoot = root, Title = "スキンを取り込みますか？",
            Content = $"{preview.Definition.Name}\n種類：{preview.Definition.Type}\nフォルダー名：{preview.Definition.Id}\n\nスキンの定義と素材をコピーします。試験的機能・部分対応です。",
            PrimaryButtonText = "取り込む", CloseButtonText = "キャンセル", DefaultButton = ContentDialogButton.Close
        }.ShowAsync();
        if (confirm != ContentDialogResult.Primary) return;
        string id = await EngineClient.ImportSkinAsync(path, preview.Revision);
        await LoadSkinChoicesAsync();
        if (_skinPicker.ItemsSource is SkinChoice[] installedChoices)
        {
            int index = Array.FindIndex(installedChoices, c => c.Id == id);
            if (index >= 0) _skinPicker.SelectedIndex = index;
            else _skinNotice.Text += "\n登録用の定義が不足しているため、このスキンでは新しい宿を作成できません。";
        }
        ShowNotice("スキンを取り込みました。", InfoBarSeverity.Success);
    }

    private async Task CreateInnAsync()
    {
        string directory = EngineClient.InnDirectory;
        Directory.CreateDirectory(directory);
        string path = Path.Combine(directory, $"{Guid.NewGuid():N}.json");
        InnView view = await EngineClient.CreateAsync(path, _innName.Text.Trim(), (_skinPicker.SelectedItem as SkinChoice)?.Id);
        SetInns(_inns.Append(new InnEntry(path, view)), path);
        _innName.Text = string.Empty;
        ShowNotice("宿を作成しました。", InfoBarSeverity.Success);
    }

    private async Task<InnView> UpdateInnAsync(string path, Func<InnEntry, Task<InnView>> update)
    {
        if (SelectedInn is not { } current || current.Path != path)
            throw new LocalizedException(L.Get("Error.InnReopen"));
        try
        {
            return await update(current);
        }
        catch (InnConflictException error)
        {
            InnView refreshed;
            try
            {
                refreshed = await EngineClient.GetAsync(path, EditIdFor(path));
            }
            catch (Exception readError)
            {
                throw new LocalizedException(L.Format("Error.InnReload", ErrorMessages.Describe(readError)), readError);
            }
            ReplaceInn(current, refreshed, -1);
            throw new InnConflictException(L.Get("Error.InnRefreshed"), error);
        }
    }

    private static Button PartyMoveButton(string label, bool down = false)
    {
        var button = CompactIconButton(Symbol.Up, label);
        if (down && button.Content is FrameworkElement icon)
        {
            icon.RenderTransformOrigin = new Windows.Foundation.Point(0.5, 0.5);
            icon.RenderTransform = new Microsoft.UI.Xaml.Media.RotateTransform { Angle = 180 };
        }
        return button;
    }

    private async Task MoveAndKeepFocusAsync(Button direction, Button otherDirection, int offset)
    {
        bool hadFocus = direction.FocusState != FocusState.Unfocused;
        int selectedBefore = _partyList.SelectedIndex;
        await RunAsync(() => MoveMemberAsync(offset));
        int selectedAfter = _partyList.SelectedIndex;
        if (selectedAfter < 0 || selectedAfter == selectedBefore) return;
        _partyList.ScrollIntoView(_partyList.Items[selectedAfter]);
        // The requested direction is disabled on reaching the end of the list.
        if (hadFocus)
            (direction.IsEnabled ? direction : otherDirection).Focus(FocusState.Programmatic);
    }

    private async Task MoveMemberAsync(int offset)
    {
        if (SelectedInn is not { } inn)
        {
            return;
        }

        int current = _partyList.SelectedIndex;
        int target = current + offset;
        if (current < 0 || target < 0 || target >= inn.View.Members.Length)
        {
            return;
        }

        int[] order = MoveOrder(inn.View.Members.Length, current, target);
        InnView view = await UpdateInnAsync(inn.Path,
            current => EngineClient.ReorderAsync(current.Path, order, current.View.Revision, EditIdFor(current.Path)));
        ReplaceInn(inn, view, target);
        ShowNotice("パーティの順番を変更しました。", InfoBarSeverity.Success);
    }

    private static int[] MoveOrder(int count, int current, int target)
    {
        var order = Enumerable.Range(0, count).ToList();
        order.RemoveAt(current);
        order.Insert(target, current);
        return order.ToArray();
    }

    private void ReplaceInn(InnEntry inn, InnView view, int selectedSlot)
    {
        SetInns(_inns.Select(entry => entry.Path == inn.Path ? new InnEntry(inn.Path, view) : entry), inn.Path);
        _partyList.SelectedIndex = selectedSlot;
    }

    private void SetInns(IEnumerable<InnEntry> entries, string? selectedPath)
    {
        _inns = entries.OrderBy(entry => entry.View.Name, StringComparer.CurrentCulture)
            .ThenBy(entry => entry.Path, StringComparer.Ordinal)
            .ToList();

        _innList.ItemsSource = _inns;
        _innList.SelectedItem = _inns.Find(entry => entry.Path == selectedPath) ?? _inns.FirstOrDefault();
        _innEmpty.Visibility = _inns.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        _innList.Visibility = _inns.Count == 0 ? Visibility.Collapsed : Visibility.Visible;
        ShowParty();
    }

    private void ShowParty()
    {
        InnView? view = SelectedInn?.View;
        _partyHeading.Text = view is null ? "パーティ" : $"パーティ（{view.Members.Length}/{MaxPartySize}人）";
        _partyHint.Text = view switch
        {
            null => "宿を選択するとパーティを表示します。",
            { HasCheckpoint: true } => "中断中の冒険があります。冒険の再開または終了後にパーティを変更できます。",
            _ => ""
        };
        _partyHint.Visibility = string.IsNullOrEmpty(_partyHint.Text) ? Visibility.Collapsed : Visibility.Visible;

        _partyList.ItemsSource = view?.Members.Select((name, index) => $"{index + 1}  {name}").ToArray();
        UpdateControls();
    }

    private void UpdateControls()
    {
        InnView? view = SelectedInn?.View;
        int count = view?.Members.Length ?? 0;
        int slot = _partyList.SelectedIndex;
        bool canEdit = !_busy && view is { HasCheckpoint: false };
        _progress.Opacity = _busy ? 1 : 0;
        _progress.IsIndeterminate = _busy;
        _innList.IsEnabled = !_busy;
        _partyList.IsEnabled = !_busy;
        _innName.IsEnabled = !_busy;
        _skinPicker.IsEnabled = !_busy;
        _create.IsEnabled = !_busy && !string.IsNullOrWhiteSpace(_innName.Text);
        _up.IsEnabled = canEdit && slot > 0;
        _down.IsEnabled = canEdit && slot >= 0 && slot < count - 1;
    }

    private async Task RunAsync(Func<Task> action)
    {
        if (_busy)
        {
            return;
        }

        _busy = true;
        UpdateControls();
        try
        {
            await action();
        }
        catch (Exception error)
        {
            ShowNotice(L.Get("Error.OperationTitle"), ErrorMessages.Describe(error), InfoBarSeverity.Error, error);
        }
        finally
        {
            _busy = false;
            UpdateControls();
        }
    }

    private void ShowNotice(string message, InfoBarSeverity severity) => _notifications.Show(message, severity);

    private void ShowNotice(string title, string message, InfoBarSeverity severity, Exception? error = null) =>
        _notifications.Show(message, severity, title, error);

    private static StackPanel Stack(params UIElement[] children)
    {
        var stack = new StackPanel { Spacing = 10 };
        foreach (UIElement child in children)
        {
            stack.Children.Add(child);
        }
        return stack;
    }

    private sealed record InnEntry(string Path, InnView View)
    {
        public override string ToString() => View.Name;
    }
}
