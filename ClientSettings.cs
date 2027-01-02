using CommunityToolkit.WinUI.Controls;
using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Automation.Peers;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Windows.Storage.Pickers;
using static IWA.LedgerTheme;

namespace IWA;

internal readonly record struct AudioVolumes(int Music, int Effects);

internal enum DialogueFontMode { Author, AlwaysMonospace, AlwaysNormal }

internal sealed record ClientSettings(int Music = 30, int Effects = 30, bool PlayMusic = true,
    bool PlayEffects = true, bool StartFullScreen = false, bool OpenLastInn = false, bool CaptureStatusBar = true,
    string? ScreenshotFolder = null, uint ThemeColor = DefaultThemeColor, bool DarkMode = false,
    bool ShareDiscordActivity = false, DialogueFontMode DialogueFontMode = DialogueFontMode.Author,
    string? DialogueFont = null, string? DialogueMonospaceFont = null, string? MidiSoundFontPath = null,
    string? MidiOutputId = null, string? MidiOutputName = null, bool? PreferExternalMidi = null, bool InnAutoSave = true,
    bool BattleRoundCollapsed = false, string? InnFolder = null,
    string? DataFolder = null, string? ScenarioFolder = null, string? PortraitFolder = null,
    string? ImportedPortraitFolder = null, bool HasFolderSettings = false, CardNameStyle NameStyle = CardFace.DefaultNameStyle,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? OriginalAudioFolder = null,
    string? MaterialFolder = null, bool DefaultClassicLayout = false, NumericDisplayMode NumericDisplay = NumericDisplayMode.Standard, int ThemePaletteVersion = 1,
    bool RebootAutoSelection = false, GaugeStyle PartyGauge = GaugeStyle.Thin, string? ScenarioEditorPath = null, bool SpendNoEffectCard = true, double TrialToolbarX = .5, double TrialToolbarY = 0)
{
    internal static string DirectoryPath
    {
        get
        {
            string inns = Path.TrimEndingDirectorySeparator(Path.GetFullPath(EngineClient.DefaultInnDirectory));
            return Path.GetDirectoryName(inns) ?? inns;
        }
    }
    private static string SettingsPath => Path.Combine(DirectoryPath, "settings.json");
    internal string ScreenshotDirectory => DataFolders.Resolve(this).Screenshots;

    private static string? Absolute(string? path) => path is not null && Path.IsPathFullyQualified(path) ? path : null;

    internal AudioVolumes PlaybackVolumes => new(PlayMusic ? Music : 0, PlayEffects ? Effects : 0);

    internal static ClientSettings Load()
    {
        try
        {
            string path = File.Exists(SettingsPath) ? SettingsPath : Path.Combine(DirectoryPath, "audio-settings.json");
            if (File.Exists(path) && File.ReadAllText(path) is { } json &&
                JsonSerializer.Deserialize<ClientSettings>(json) is { } saved)
            {
                using var raw = JsonDocument.Parse(json);
                bool oldPalette = !raw.RootElement.TryGetProperty(nameof(ThemePaletteVersion), out _);
                return saved with
                {
                    PartyGauge = Enum.IsDefined(saved.PartyGauge) ? saved.PartyGauge : GaugeStyle.Thin,
                    NameStyle = Enum.IsDefined(saved.NameStyle) ? saved.NameStyle : CardFace.DefaultNameStyle,
                    NumericDisplay = IWA.NumericDisplay.NormalizePreference(saved.NumericDisplay),
                    ScenarioEditorPath = Absolute(saved.ScenarioEditorPath),
                    TrialToolbarX = double.IsFinite(saved.TrialToolbarX) ? Math.Clamp(saved.TrialToolbarX, 0, 1) : .5,
                    TrialToolbarY = double.IsFinite(saved.TrialToolbarY) ? Math.Clamp(saved.TrialToolbarY, 0, 1) : 0,
                    Music = Math.Clamp(saved.Music, 0, 100),
                    Effects = Math.Clamp(saved.Effects, 0, 100),
                    DialogueFontMode = Enum.IsDefined(saved.DialogueFontMode) ? saved.DialogueFontMode : DialogueFontMode.Author,
                    InnFolder = Absolute(saved.InnFolder),
                    DataFolder = Absolute(saved.DataFolder),
                    PortraitFolder = Absolute(saved.PortraitFolder),
                    ImportedPortraitFolder = Absolute(saved.ImportedPortraitFolder),
                    // The old audio-only choice also remains valid for the unified lookup.
                    MaterialFolder = Absolute(saved.MaterialFolder) ?? Absolute(saved.OriginalAudioFolder),
                    OriginalAudioFolder = null,
                    ScenarioFolder = saved.HasFolderSettings ? Absolute(saved.ScenarioFolder) : ScenarioFiles.LegacyDirectory(),
                    ScreenshotFolder = saved.ScreenshotFolder is { } folder && Path.IsPathFullyQualified(folder) ? folder : null,
                    ThemeColor = saved.ThemeColor switch
                    {
                        1 => PreviousBlue,
                        2 => PreviousGreen,
                        PreviousDefaultRed when oldPalette => DefaultThemeColor,
                        >= 0xFF000000 => saved.ThemeColor,
                        _ => DefaultThemeColor
                    },
                    ThemePaletteVersion = 1
                };
            }
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or JsonException)
        {
            System.Diagnostics.Trace.TraceWarning("Could not load settings: {0}", error);
        }
        return new(ScenarioFolder: ScenarioFiles.LegacyDirectory());
    }

    internal void Save()
    {
        string path = SettingsPath;
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        string temporary = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            File.WriteAllText(temporary, JsonSerializer.Serialize(this with { HasFolderSettings = true }));
            File.Move(temporary, path, overwrite: true);
        }
        finally { File.Delete(temporary); }
    }
}

internal static class SettingsDialog
{
    internal static async Task<(ClientSettings Settings, bool Debug)> ShowAsync(FrameworkElement screen, ClientSettings original, GameAudio audio,
        bool discordAvailable, bool editSupported, bool canSwitch, bool canChangeMaterial, bool canOperate)
    {
        var playMusic = Check("BGMを再生する", original.PlayMusic);
        var music = VolumeSlider("BGM", original.Music, playMusic, out var musicRow);
        var playEffects = Check("効果音を再生する", original.PlayEffects);
        var effects = VolumeSlider("効果音", original.Effects, playEffects, out var effectsRow);
        var soundFont = audio.SoundFont;
        var soundFontName = Text("", NoteSize, role: FontRole.Status);
        var soundFontStatus = Text("", NoteSize, Muted, role: FontRole.Status);
        AutomationProperties.SetLiveSetting(soundFontStatus, AutomationLiveSetting.Polite);
        var chooseSoundFont = Button("ファイルを選ぶ…", ButtonRole.Standard, accessibleName: "SoundFontファイルを選ぶ");
        var resetSoundFont = Button(MidiSoundFont.HasBundledBank ? "同梱音源に戻す" : "選択を解除", ButtonRole.Subtle);
        var soundFontSettings = Stack(6, Text("アプリ内音源（SoundFont）", BodySize, role: FontRole.FieldLabel), soundFontName,
            SettingsRow(chooseSoundFont, resetSoundFont), soundFontStatus,
            Text("保存後、次に開始するMIDIから変わります。再生中の曲はそのままです。", NoteSize, Muted, role: FontRole.Status));
        void ShowSoundFont(string? message = null)
        {
            soundFontName.Text = soundFont.Name;
            resetSoundFont.IsEnabled = soundFont.Path is not null;
            soundFontStatus.Text = message ?? soundFont.FallbackNotice ?? "";
            soundFontStatus.Visibility = soundFontStatus.Text.Length == 0 ? Visibility.Collapsed : Visibility.Visible;
        }
        ShowSoundFont();
        var midiDestination = audio.MidiDestination;
        var midiOutputs = new ComboBox { HorizontalAlignment = HorizontalAlignment.Stretch };
        StylePaperComboBox(midiOutputs, standardSize: true);
        FormSizing.Selector(midiOutputs,variableExample:"Windows MIDI Services Virtual MIDI Port (長い機器名)");
        AutomationProperties.SetName(midiOutputs, "MIDI出力先");
        var midiFallback = Text("出力先を選ばず保存すると、次の曲はアプリ内音源で再生します。",
            NoteSize, Muted, role: FontRole.Status);
        AutomationProperties.SetLiveSetting(midiFallback, AutomationLiveSetting.Polite);
        var midiOutputStatus = Text("", NoteSize, Muted, role: FontRole.Status);
        midiOutputStatus.Visibility = Visibility.Collapsed;
        AutomationProperties.SetLiveSetting(midiOutputStatus, AutomationLiveSetting.Polite);
        var findMidiOutputs = Button("出力先を探す", ButtonRole.Standard);
        var midiDocs = new PointerLinkButton
        {
            Content = "Microsoftの詳細を見る",
            NavigateUri = new Uri("https://microsoft.github.io/MIDI/"),
            Padding = new Thickness(0)
        };
        var midiHelp = new Expander
        {
            Header = Text("MIDI Servicesとは？", NoteSize, role: FontRole.FieldLabel),
            IsExpanded = false,
            Margin = new Thickness(0, 4, 0, 0),
            HorizontalAlignment = HorizontalAlignment.Stretch,
            HorizontalContentAlignment = HorizontalAlignment.Stretch,
            Content = Stack(3,
                Text("Windowsに登録したソフト音源や外部機器で、MIDIの曲を鳴らす仕組みです。出力先がない場合は、アプリ内音源で再生します。",
                    NoteSize, Muted, role: FontRole.Status),
                midiDocs)
        };
        AutomationProperties.SetName(midiHelp, "MIDI Servicesとは？");
        StyleExpander(midiHelp);
        var midiOutputSettings = Stack(6, Text("MIDI 1.0互換ポート",
                BodySize, role: FontRole.FieldLabel),
            FormSizing.LeftField(midiOutputs), midiFallback, findMidiOutputs, midiOutputStatus,
            Text("外部出力はフェード指定のない主BGMのみです。",
                NoteSize, Muted, role: FontRole.Status), midiHelp);
        var noMidiEndpoint = new WindowsMidiDestination(null, "出力先未選択");
        bool refreshingMidiOptions = false;
        void ShowMidiFallback() =>
            midiFallback.Visibility = midiDestination.Id is null ? Visibility.Visible : Visibility.Collapsed;
        void ReplaceMidiOptions(WindowsMidiDestination[] destinations)
        {
            var selected = midiDestination;
            var options = new List<WindowsMidiDestination> { noMidiEndpoint };
            options.AddRange(destinations);
            var available = options.Find(output => output.Id == selected.Id);
            if (available is null)
            {
                available = selected;
                options.Add(selected);
            }
            refreshingMidiOptions = true;
            try
            {
                midiOutputs.ItemsSource = options;
                midiOutputs.SelectedItem = available;
            }
            finally { refreshingMidiOptions = false; }
            ShowMidiFallback();
        }
        ReplaceMidiOptions([]);
        midiOutputs.SelectionChanged += (_, _) =>
        {
            if (refreshingMidiOptions || midiOutputs.SelectedItem is not WindowsMidiDestination output) return;
            midiDestination = output.Id is null ? WindowsMidiDestination.Internal : output;
            ShowMidiFallback();
        };
        findMidiOutputs.Click += async (_, _) =>
        {
            findMidiOutputs.IsEnabled = false;
            midiOutputStatus.Text = "出力先を調べています…";
            midiOutputStatus.Visibility = Visibility.Visible;
            try
            {
                if (!WindowsMidiOutput.IsServiceMode)
                {
                    ReplaceMidiOptions([]);
                    midiOutputStatus.Text = "このPCではWindows MIDI Servicesの互換モードを確認できません。";
                    return;
                }
                var outputs = await WindowsMidiOutput.ListAsync();
                ReplaceMidiOptions(outputs);
                midiOutputStatus.Text = outputs.Length == 0 ? "利用できる出力先がありません。アプリ内音源を使用できます。" :
                    midiDestination.Id is { } id && !outputs.Any(output => output.Id == id)
                        ? "設定済みの出力先は現在利用できません。出力できない場合はアプリ内音源を使用します。" : "";
            }
            catch (Exception error) when (error is not OutOfMemoryException)
            {
                midiOutputStatus.Text = "Windows MIDI出力先を取得できませんでした。";
            }
            finally
            {
                midiOutputStatus.Visibility = midiOutputStatus.Text.Length == 0 ? Visibility.Collapsed : Visibility.Visible;
                findMidiOutputs.IsEnabled = true;
            }
        };
        var midiMode = new ComboBox
        {
            ItemsSource = new[] { "SoundFont（アプリ内音源）", "Windows MIDI Services（外部出力）" },
            SelectedIndex = (original.PreferExternalMidi ?? (original.MidiOutputId is not null)) ? 1 : 0,
            HorizontalAlignment = HorizontalAlignment.Stretch
        };
        StylePaperComboBox(midiMode, standardSize: true);
        FormSizing.Selector(midiMode,midiMode.Items.OfType<string>());
        AutomationProperties.SetName(midiMode, "MIDIの再生方法");
        void ShowMidiMode()
        {
            bool external = midiMode.SelectedIndex == 1;
            soundFontSettings.Visibility = external ? Visibility.Collapsed : Visibility.Visible;
            midiOutputSettings.Visibility = external ? Visibility.Visible : Visibility.Collapsed;
        }
        midiMode.SelectionChanged += (_, _) => ShowMidiMode();
        ShowMidiMode();
        var midiSettings = SettingsGroup("MIDIの詳細設定",
            Setting("MIDIの再生方法", Stack(9, FormSizing.LeftField(midiMode), soundFontSettings, midiOutputSettings)));
        midiSettings.Margin = new Thickness(0, 12, 0, 0);
        // Discover ports only when the user asks, not when opening the dialog or this section.
        var soundSettings = Stack(10, musicRow, effectsRow, midiSettings);
        var fullScreen = Check("起動時に全画面表示にする", original.StartFullScreen);
        var mode = new ComboBox
        {
            ItemsSource = new[] { "ライト", "ダーク" },
            SelectedIndex = original.DarkMode ? 1 : 0
        };
        StylePaperComboBox(mode, standardSize: true);
        AutomationProperties.SetName(mode, "表示モード");
        var adventureLayout = new ComboBox
        {
            ItemsSource = new[] { "通常レイアウト", "互換レイアウト" },
            SelectedIndex = original.DefaultClassicLayout ? 1 : 0
        };
        StylePaperComboBox(adventureLayout, standardSize: true);
        AutomationProperties.SetName(adventureLayout, "冒険のレイアウト");
        var debugMode = Check("デバッグモード", NumericDisplay.Debug);
        AutomationProperties.SetAutomationId(debugMode, "DebugModeToggle");
        debugMode.IsEnabled = canOperate;
        debugMode.Visibility = canOperate ? Visibility.Visible : Visibility.Collapsed;
        var debugHint = Text("デバッグモードでは隠された情報が表示され、編集機能も使えます。宿を出ると解除されます。", NoteSize, Muted, role: FontRole.Status);
        debugHint.Visibility = canOperate ? Visibility.Visible : Visibility.Collapsed;
        var numericDisplay = new ComboBox
        {
            ItemsSource = new[] { "標準（数値を隠す）", "数値表示" },
            SelectedIndex = (int)NumericDisplay.NormalizePreference(original.NumericDisplay)
        };
        StylePaperComboBox(numericDisplay, standardSize: true);
        AutomationProperties.SetName(numericDisplay, "ゲーム内の数値表示");
        var numericHint = Text("", NoteSize, Muted, role: FontRole.Status);
        void ShowNumericHint()
        {
            bool debugging = canOperate && debugMode.IsChecked == true;
            numericDisplay.IsEnabled = !debugging;
            numericHint.Text = debugging ? "デバッグ表示を適用中。解除すると選択した表示に戻ります。" :
                numericDisplay.SelectedIndex == 1
                    ? "HPや能力値、カード性能などを数値で確認します。暴露していない敵の情報は隠します。"
                    : "CardWirth従来の段階表示で遊びます。";
        }
        debugMode.Checked += (_, _) => ShowNumericHint();
        debugMode.Unchecked += (_, _) => ShowNumericHint();
        numericDisplay.SelectionChanged += (_, _) => ShowNumericHint();
        ShowNumericHint();
        var picker = new ColorPicker
        {
            Color = ColorFromRgb(original.ThemeColor),
            IsColorChannelTextInputVisible = false,
            IsMoreButtonVisible = false,
            IsColorPreviewVisible = false,
            Orientation = Orientation.Horizontal
        };
        var closePicker = Button("戻る", ButtonRole.Standard, accessibleName: "カラーピッカーを閉じる");
        closePicker.HorizontalAlignment = HorizontalAlignment.Center;
        closePicker.MinWidth = 160;
        var pickerPage = new Grid
        {
            Visibility = Visibility.Collapsed,
            RowSpacing = 5,
            RowDefinitions = { new RowDefinition(), new RowDefinition { Height = GridLength.Auto } },
            Children =
            {
                new ScrollViewer { Content = picker, VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
                    HorizontalScrollBarVisibility = ScrollBarVisibility.Auto, HorizontalScrollMode = ScrollMode.Auto },
                closePicker
            }
        };
        Grid.SetRow(closePicker, 1);
        var colorButton = Button("色を選ぶ…", ButtonRole.Standard, accessibleName: "テーマカラーを選ぶ");
        var swatch = new Border
        {
            Background = new SolidColorBrush(picker.Color), Width = 22, Height = 22,
            BorderBrush = Edge, BorderThickness = new Thickness(1), VerticalAlignment = VerticalAlignment.Center
        };
        var colorCode = Text("", NoteSize);
        var resetColor = Button("既定色に戻す", ButtonRole.Subtle, () => picker.Color = ColorFromRgb(DefaultThemeColor));
        var nameStyle = new ComboBox
        {
            ItemsSource = new[] { "暗いグラデーション", "明るいグラデーション", "半透明の墨色", "半透明の生成り",
                "白文字に濃い縁取り", "黒文字に白い影" },
            SelectedIndex = (int)original.NameStyle
        };
        StylePaperComboBox(nameStyle, standardSize: true);
        AutomationProperties.SetName(nameStyle, "カード名の装飾");
        var sample = new CardFace("貼紙を見る", ClassicPictures.HasPicture("COMMAND6")
            ? ClassicPictures.Picture("COMMAND6", Microsoft.UI.Composition.CompositionStretch.Uniform)
            : Icon(Symbol.Document), sampleStyle: original.NameStyle);
        var sampleFrame = sample.Frame(width: 104);
        sampleFrame.HorizontalAlignment = HorizontalAlignment.Center;
        nameStyle.SelectionChanged += (_, _) =>
        {
            if (nameStyle.SelectedIndex >= 0) sample.ApplyNameStyle((CardNameStyle)nameStyle.SelectedIndex);
        };
        var gauge = new ComboBox
        {
            ItemsSource = new[] { "A1　細め", "A2　標準", "A3　短い目盛り", "A4　グラデーション" },
            SelectedIndex = (int)original.PartyGauge
        };
        StylePaperComboBox(gauge, standardSize: true);
        AutomationProperties.SetName(gauge, "冒険者の体力ゲージ");
        var preview = new Grid { ColumnSpacing = 8, Height = 18, MaxWidth = 480, IsHitTestVisible = false };
        void PreviewGauge()
        {
            if (gauge.SelectedIndex < 0) return;
            preview.Children.Clear();
            preview.ColumnDefinitions.Clear();
            foreach (var (label, count) in new[] { ("", 5), ("負傷", 3), ("重傷", 1) })
            {
                var health = HealthPresentation.Create(label, null, null, count, false, false, false)!.Value;
                var track = new PartyHealthTrack(health, (GaugeStyle)gauge.SelectedIndex);
                track.Fit(128);
                var frame = new Border { Background = Brush(0x242527), Padding = new Thickness(1),
                    Child = track, VerticalAlignment = VerticalAlignment.Center };
                Grid.SetColumn(frame, preview.ColumnDefinitions.Count);
                preview.ColumnDefinitions.Add(new());
                preview.Children.Add(frame);
            }
        }
        gauge.SelectionChanged += (_, _) => PreviewGauge();
        PreviewGauge();
        // Keep the pickers and their live previews aligned across rows, including wrapped labels.
        var settingsRows = new List<(Grid Row, FrameworkElement Caption, FrameworkElement Input)>();
        Grid OptionRow(string label, FrameworkElement control, UIElement? detail = null)
        {
            var text = Text(label, BodySize, role: FontRole.FieldLabel);
            FrameworkElement caption = detail is null ? text : SettingsRow(text, detail);
            control.HorizontalAlignment = HorizontalAlignment.Stretch;
            if(control is ComboBox combo) FormSizing.Selector(combo,combo.Items.Select(i=>i?.ToString()??""),"長いフォント名や表示方式の選択肢を確認");
            var row = new Grid
            {
                ColumnSpacing = 16, RowSpacing = 8,
                ColumnDefinitions = { new ColumnDefinition(), new ColumnDefinition() },
                RowDefinitions = { new RowDefinition { Height = GridLength.Auto }, new RowDefinition { Height = GridLength.Auto } },
                Children = { caption, control }
            };
            row.ColumnDefinitions[0].MaxWidth=FormSizing.TextWidth("冒険者の体力ゲージを表示",text.FontFamily,text.FontSize)+16;
            if(double.IsFinite(control.MaxWidth))row.ColumnDefinitions[1].MaxWidth=control.MaxWidth;
            settingsRows.Add((row, caption, control));
            return row;
        }
        StackPanel Section(string label, params UIElement[] rows)
        {
            var heading = Heading(label, SectionTitleSize);
            AutomationProperties.SetHeadingLevel(heading, AutomationHeadingLevel.Level2);
            return Stack(12, heading, Stack(16, rows));
        }
        var colors = SettingsRow(swatch, colorCode);
        var colorActions = SettingsRow(colorButton, resetColor);
        var theme = OptionRow("テーマカラー", colorActions, colors);
        var displaySettings = Stack(24,
            Section("ウィンドウと配色", fullScreen, OptionRow("表示モード", mode), theme),
            Section("ゲームの表示", OptionRow("冒険のレイアウト", adventureLayout),
                Stack(8, OptionRow("ゲーム内の数値表示", numericDisplay), numericHint)),
            Section("カードの表示", Stack(8, OptionRow("冒険者の体力ゲージ", gauge), preview),
                Stack(12, OptionRow("カード名の装飾", nameStyle), sampleFrame)));
        var innAutoSave = Check("宿のオートセーブ", original.InnAutoSave);
        innAutoSave.Visibility = editSupported ? Visibility.Visible : Visibility.Collapsed;
        var rebootAutoSelection = Check("Py式の自動選択（試験的）", original.RebootAutoSelection);
        AutomationProperties.SetAutomationId(rebootAutoSelection, "RebootAutoSelection");
        var rebootHint = Text("WSNの戦闘で自動選択するカードや対象が変わります。次の自動選択から有効になります。Classic・NEXTでは変わりません。", NoteSize, Muted, role: FontRole.Status);
        var rebootSettings = Stack(4, rebootAutoSelection, rebootHint);
        var spendNoEffect = Check("探索中、効果がなくても使用回数を減らす", original.SpendNoEffectCard);
        AutomationProperties.SetAutomationId(spendNoEffect, "SpendNoEffectCard");
        var spendSettings = Stack(4, spendNoEffect, Text("Classic・WSNの探索中に適用されます。NEXTと戦闘中の処理は変わりません。", NoteSize, Muted, role: FontRole.Status));
        var lastInn = Check("起動時に最後に開いた宿に入る", original.OpenLastInn);
        var discordActivity = Check("Discord にプレイ状況を表示する", original.ShareDiscordActivity);
        discordActivity.Visibility = discordAvailable ? Visibility.Visible : Visibility.Collapsed;
        var statusBar = Check("スクリーンショットにステータスバーを含める", original.CaptureStatusBar);
        var title = Heading("設定", PageTitleSize);
        var dialog = new CenteredActionDialog
        {
            XamlRoot = screen.XamlRoot, Title = title, PrimaryButtonText = "保存", CloseButtonText = "キャンセル",
            DefaultButton = ContentDialogButton.Primary,
            RequestedTheme = DisplayTheme,
            FontFamily = UiFonts.For(FontRole.Body),
        };
        var status = Text("", NoteSize, role: FontRole.Status);
        status.Visibility = Visibility.Collapsed;
        var folders = original;
        var scenarioEditor = ScenarioEditorSettings.Control(screen, original.ScenarioEditorPath,
            path => folders = folders with { ScenarioEditorPath = path }, dialog);
        var refreshPaths = new List<Action>();
        const string copyLabel = "現在のデータを新しい保存先にコピーする";
        var copy = Check(copyLabel, false);
        copy.Content = Text(copyLabel, BodySize, role: FontRole.Body);
        AutomationProperties.SetName(copy, copyLabel);
        copy.Visibility = Visibility.Collapsed;
        var copyHint = Text("変更した項目だけをコピーします。元のファイルは残り、同名のファイルは上書きしません。",
            NoteSize, Muted, role: FontRole.Status);
        copyHint.Visibility = Visibility.Collapsed;
        var rootSettings = FolderControl("データの保存先", () => folders.DataFolder ?? ClientSettings.DirectoryPath,
            () => folders.DataFolder, path => folders = folders with { DataFolder = path }, canSwitch);
        var materialFolder = FolderControl("原作・Pyの素材フォルダー",
            () => folders.MaterialFolder ?? "同梱素材のみ",
            () => folders.MaterialFolder, path => folders = folders with { MaterialFolder = path }, canChangeMaterial);
        var materialHint = Text(canChangeMaterial
            ? "CardWirth本体またはPyのフォルダーを指定すると、シナリオにない画像・BGM・効果音を探します。元のファイルは変更しません。"
            : "冒険を中断するか、宿に戻ると素材フォルダーを変更できます。",
            NoteSize, Muted, role: FontRole.Status);
        var details = SettingsGroup("保存先を個別に設定する",
            FolderControl("宿データの保存先", () => DataFolders.Resolve(folders).Inns,
                () => folders.InnFolder, path => folders = folders with { InnFolder = path },
                canSwitch && EngineClient.InnOverride is null),
            FolderControl("シナリオの保存先", () => DataFolders.Resolve(folders).Scenarios,
                () => folders.ScenarioFolder, path => folders = folders with { ScenarioFolder = path },
                canSwitch && ScenarioFiles.Override is null),
            FolderControl("顔画像の保存先", () => DataFolders.Resolve(folders).Portraits,
                () => folders.PortraitFolder, path => folders = folders with { PortraitFolder = path }, canSwitch),
            FolderControl("移行した顔画像の保存先", () => DataFolders.Resolve(folders).ImportedPortraits,
                () => folders.ImportedPortraitFolder, path => folders = folders with { ImportedPortraitFolder = path }, canSwitch),
            FolderControl("スクリーンショットの保存先", () => folders.ScreenshotDirectory,
                () => folders.ScreenshotFolder, path => folders = folders with { ScreenshotFolder = path },
                true, screenshots: true));
        var folderHint = Text(canSwitch
            ? "個別に指定した場所を優先します。コピーする場合は、保存前に各フォルダーを確認してください。"
            : "宿を閉じると、スクリーンショット以外の保存先も変更できます。",
            NoteSize, Muted, role: FontRole.Status);
        var dialogueMode = new ComboBox
        {
            ItemsSource = new[] { "作者の指定に従う", "常に等幅", "常に通常" },
            SelectedIndex = (int)original.DialogueFontMode
        };
        StylePaperComboBox(dialogueMode, standardSize: true);
        AutomationProperties.SetName(dialogueMode, "会話の表示方針");
        var dialogueFont = FontPicker("通常フォント", original.DialogueFont,
            new(null, "従来の会話フォント"), new("Yu Mincho", "游明朝"), new("Yu Gothic UI", "游ゴシック UI"),
            new("BIZ UDPMincho Medium", "BIZ UDP明朝"), new("BIZ UDPGothic", "BIZ UDPゴシック"),
            new("Meiryo", "メイリオ"));
        var monospaceFont = FontPicker("等幅フォント", original.DialogueMonospaceFont,
            new(null, "BIZ UD明朝（Medium・既定）"), new("BIZ UDGothic", "BIZ UDゴシック"),
            new(UiFonts.MsMincho, "MS 明朝"), new(UiFonts.MsGothic, "MS ゴシック"),
            new("UD Digi Kyokasho N", "UD デジタル 教科書体 N"));
        var categories = new SelectorBar();
        StyleIndexTabs(categories, emphasized:true);
        AutomationProperties.SetName(categories, "設定の分類");
        var pages = new Grid();
        var layout = new Grid
        {
            RowDefinitions = { new RowDefinition { Height = GridLength.Auto }, new RowDefinition() },
            Children = { categories, pages }
        };
        Grid.SetRow(pages, 1);
        var tabs = new ContentControl
        {
            Content = layout, IsTabStop = false,
            HorizontalContentAlignment = HorizontalAlignment.Stretch,
            VerticalContentAlignment = VerticalAlignment.Stretch
        };

        void AddPage(string title, params UIElement[] controls)
        {
            var item = new SelectorBarItem { Text = title, FontFamily = UiFonts.For(FontRole.Body),
                FontSize = UiFonts.Size(FontRole.Body, 17) };
            categories.Items.Add(item);
            var panel = new StackPanel { Spacing = 8, Padding = new Thickness(4, 16, 16, 12) };
            foreach (var control in controls) panel.Children.Add(control);
            pages.Children.Add(new ScrollViewer { Content = panel, Visibility = Visibility.Collapsed,
                VerticalScrollBarVisibility = ScrollBarVisibility.Auto });
        }
        AddPage("一般", lastInn, innAutoSave, spendSettings, rebootSettings, debugMode, debugHint, discordActivity, statusBar, rootSettings, folderHint,
            copy, copyHint, details, materialFolder, materialHint, scenarioEditor);
        AddPage("画面", displaySettings);
        AddPage("会話", Stack(16, OptionRow("会話の表示方針", dialogueMode),
            OptionRow("通常フォント", dialogueFont), OptionRow("等幅フォント", monospaceFont)));
        AddPage("サウンド", soundSettings);
        categories.SelectionChanged += (_, _) =>
        {
            for (int i = 0; i < categories.Items.Count; i++)
                pages.Children[i].Visibility = categories.Items[i] == categories.SelectedItem
                    ? Visibility.Visible : Visibility.Collapsed;
        };
        categories.SelectedItem = categories.Items[0];
        dialog.PadShortcut = action =>
        {
            if (action is not (PadAction.Previous or PadAction.Next) || !tabs.IsEnabled || tabs.Visibility != Visibility.Visible)
                return false;
            int count = categories.Items.Count;
            if (count == 0) return true;
            int index = categories.Items.IndexOf(categories.SelectedItem);
            int delta = action == PadAction.Next ? 1 : -1;
            var next = categories.Items[(Math.Max(0, index) + delta + count) % count];
            categories.SelectedItem = next;
            next.Focus(FocusState.Keyboard);
            return true;
        };
        dialog.Content = new Grid
        {
            RowDefinitions = { new RowDefinition(), new RowDefinition { Height = GridLength.Auto } },
            Children = { tabs, pickerPage, status }
        };
        AutomationProperties.SetName(dialog, "設定");
        dialog.Resources["ContentDialogMaxWidth"] = 956d;
        dialog.Resources["ContentDialogMaxHeight"] = 1100d;
        // Avoid spending the entire minimum-height viewport on title and footer padding.
        dialog.Resources["ContentDialogPadding"] = new Thickness(14);
        dialog.Resources["ContentDialogTitleMargin"] = new Thickness(0, 0, 0, 6);
        if (!UseContrastTheme)
        {
            dialog.Background = PopupPaper;
            dialog.BorderBrush = Binding;
            dialog.Resources["AccentFillColorDefaultBrush"] = Seal;
            dialog.Resources["AccentFillColorSecondaryBrush"] = Seal;
            dialog.Resources["AccentFillColorTertiaryBrush"] = Seal;
        }
        Grid.SetRow(status, 1);
        colorButton.Click += (_, _) => ShowPicker(true);
        closePicker.Click += (_, _) => ShowPicker(false);

        void ShowPicker(bool show)
        {
            dialog.Title = show || dialog.XamlRoot?.Size.Height < 400 ? null : title;
            dialog.PrimaryButtonText = show ? "" : "保存";
            dialog.CloseButtonText = show ? "" : "キャンセル";
            tabs.Visibility = show ? Visibility.Collapsed : Visibility.Visible;
            pickerPage.Visibility = show ? Visibility.Visible : Visibility.Collapsed;
            (show ? closePicker : colorButton).Focus(FocusState.Programmatic);
        }

        uint SelectedColor() => 0xFF000000u | (uint)(picker.Color.R << 16 | picker.Color.G << 8 | picker.Color.B);

        void PreviewTheme()
        {
            uint color = SelectedColor();
            ((SolidColorBrush)swatch.Background).Color = picker.Color;
            colorCode.Text = $"#{color & 0xFFFFFF:X6}";
            resetColor.IsEnabled = color != DefaultThemeColor;
            ApplyTheme(color, mode.SelectedIndex == 1);
            if (dialog.RequestedTheme != DisplayTheme)
                screen.RequestedTheme = dialog.RequestedTheme = DisplayTheme;
        }
        picker.ColorChanged += (_, _) => PreviewTheme();
        mode.SelectionChanged += (_, _) => PreviewTheme();
        PreviewTheme();

        ClientSettings Read() => new((int)music.Value, (int)effects.Value,
            playMusic.IsChecked == true, playEffects.IsChecked == true,
            fullScreen.IsChecked == true, lastInn.IsChecked == true, statusBar.IsChecked == true, folders.ScreenshotFolder,
            SelectedColor(), mode.SelectedIndex == 1, discordActivity.IsChecked == true,
            (DialogueFontMode)dialogueMode.SelectedIndex,
            (dialogueFont.SelectedItem as FontOption)?.Family, (monospaceFont.SelectedItem as FontOption)?.Family,
            soundFont.Path, midiMode.SelectedIndex == 1 ? midiDestination.Id : null,
            midiMode.SelectedIndex == 1 && midiDestination.Id is not null ? midiDestination.Label : null,
            midiMode.SelectedIndex == 1, editSupported ? innAutoSave.IsChecked == true : original.InnAutoSave,
            original.BattleRoundCollapsed, folders.InnFolder, folders.DataFolder, folders.ScenarioFolder,
            folders.PortraitFolder, folders.ImportedPortraitFolder, true, (CardNameStyle)nameStyle.SelectedIndex,
            OriginalAudioFolder: null, MaterialFolder: folders.MaterialFolder,
            DefaultClassicLayout: adventureLayout.SelectedIndex == 1, NumericDisplay: (NumericDisplayMode)numericDisplay.SelectedIndex,
            RebootAutoSelection: rebootAutoSelection.IsChecked == true, PartyGauge: (GaugeStyle)gauge.SelectedIndex,
            ScenarioEditorPath: folders.ScenarioEditorPath, SpendNoEffectCard: spendNoEffect.IsChecked == true,
            TrialToolbarX: original.TrialToolbarX, TrialToolbarY: original.TrialToolbarY);

        resetSoundFont.Click += (_, _) =>
        {
            soundFont = MidiSoundFont.Default;
            ShowSoundFont();
        };
        chooseSoundFont.Click += async (_, _) =>
        {
            chooseSoundFont.IsEnabled = resetSoundFont.IsEnabled = false;
            dialog.IsPrimaryButtonEnabled = false;
            string? message = null;
            try
            {
                var picker = new FileOpenPicker();
                picker.FileTypeFilter.Add(".sf2");
                WinRT.Interop.InitializeWithWindow.Initialize(picker,
                    Microsoft.UI.Win32Interop.GetWindowFromWindowId(screen.XamlRoot.ContentIslandEnvironment.AppWindowId));
                if (await picker.PickSingleFileAsync() is { Path.Length: > 0 } file)
                {
                    string path = file.Path;
                    var picked = await Task.Run(() => MidiSoundFont.Load(path));
                    if (picked.Error is null) soundFont = picked;
                    else message = $"{picked.Error} 音源は変更していません。";
                }
            }
            catch (Exception error) when (error is not OutOfMemoryException)
            {
                message = "SoundFontファイルを選択できませんでした。";
            }
            finally
            {
                ShowSoundFont(message);
                chooseSoundFont.IsEnabled = true;
                dialog.IsPrimaryButtonEnabled = true;
            }
        };

        void PreviewAudio()
        {
            music.IsEnabled = playMusic.IsChecked == true;
            effects.IsEnabled = playEffects.IsChecked == true;
            audio.SetVolumes(Read().PlaybackVolumes);
        }
        music.ValueChanged += (_, _) => PreviewAudio();
        effects.ValueChanged += (_, _) => PreviewAudio();
        playMusic.Checked += (_, _) => PreviewAudio();
        playMusic.Unchecked += (_, _) => PreviewAudio();
        playEffects.Checked += (_, _) => PreviewAudio();
        playEffects.Unchecked += (_, _) => PreviewAudio();
        PreviewAudio();

        var saved = original;
        bool savedDebug = NumericDisplay.Debug;
        var savedSoundFont = audio.SoundFont;
        var savedMidiDestination = audio.MidiDestination;
        bool saving = false;
        dialog.Closing += (_, args) => { if (saving) args.Cancel = true; };
        dialog.BeforePrimaryAsync = async () =>
        {
            try
            {
                var updated = Read();
                var next = DataFolders.Resolve(updated);
                if (next != DataFolders.Current)
                {
                    saving = true;
                    tabs.IsEnabled = dialog.IsPrimaryButtonEnabled = false;
                    bool copying = copy.IsChecked == true;
                    status.Text = copying ? "データをコピーしています…" : "保存先を確認しています…";
                    status.Visibility = Visibility.Visible;
                    await Task.Run(() => next.Prepare(DataFolders.Current, copying));
                }
                updated.Save();
                saved = updated;
                if (canOperate) savedDebug = debugMode.IsChecked == true;
                savedSoundFont = soundFont;
                savedMidiDestination = midiDestination;
                return true;
            }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
            {
                status.Text = $"設定を保存できませんでした。{error.Message}";
                status.Visibility = Visibility.Visible;
                return false;
            }
            finally
            {
                saving = false;
                tabs.IsEnabled = dialog.IsPrimaryButtonEnabled = true;
            }
        };

        SettingsCard FolderControl(string folderLabel, Func<string> currentPath, Func<string?> selected,
            Action<string?> changed, bool enabled, bool screenshots = false)
        {
            string chooseName = screenshots ? "保存先のフォルダーを選択" : folderLabel + "を選択";
            string resetName = screenshots ? "既定に戻す" : folderLabel + "を既定に戻す";
            var location = screenshots ? PickerLocationId.PicturesLibrary : PickerLocationId.DocumentsLibrary;
            var folderPath = new CenteredEntry
            {
                IsReadOnly = true, Text = currentPath(), TextWrapping = TextWrapping.Wrap
            };
            StyleEntry(folderPath, NoteSize, FieldHeight);
            AutomationProperties.SetName(folderPath, folderLabel);
            var chooseFolder = Button("変更…", ButtonRole.Standard, accessibleName: chooseName);
            var resetFolder = Button("既定に戻す", ButtonRole.Subtle, accessibleName: resetName);
            chooseFolder.IsEnabled = enabled;
            resetFolder.IsEnabled = enabled && selected() is not null;
            var folderSettings = Setting(folderLabel, Stack(4, folderPath, SettingsRow(chooseFolder, resetFolder)));
            refreshPaths.Add(() =>
            {
                folderPath.Text = currentPath();
                resetFolder.IsEnabled = enabled && selected() is not null;
            });
            void SetFolder(string? folder)
            {
                changed(folder);
                foreach (var refresh in refreshPaths) refresh();
                copy.Visibility = copyHint.Visibility = DataFolders.Resolve(folders) == DataFolders.Current
                    ? Visibility.Collapsed : Visibility.Visible;
                if (copy.Visibility == Visibility.Collapsed) copy.IsChecked = false;
                status.Visibility = Visibility.Collapsed;
            }
            resetFolder.Click += (_, _) => SetFolder(null);
            chooseFolder.Click += async (_, _) =>
            {
                chooseFolder.IsEnabled = false;
                dialog.IsPrimaryButtonEnabled = false;
                status.Visibility = Visibility.Collapsed;
                try
                {
                    var picker = new FolderPicker { SuggestedStartLocation = location };
                    picker.FileTypeFilter.Add("*");
                    WinRT.Interop.InitializeWithWindow.Initialize(picker,
                        Microsoft.UI.Win32Interop.GetWindowFromWindowId(screen.XamlRoot.ContentIslandEnvironment.AppWindowId));
                    if (await picker.PickSingleFolderAsync() is { Path.Length: > 0 } folder)
                        SetFolder(folder.Path);
                }
                catch (Exception error)
                {
                    System.Diagnostics.Trace.TraceWarning("Could not choose a folder: {0}", error);
                    status.Text = "フォルダーを選択できませんでした。";
                    status.Visibility = Visibility.Visible;
                }
                finally
                {
                    chooseFolder.IsEnabled = true;
                    dialog.IsPrimaryButtonEnabled = true;
                }
            };

            return folderSettings;
        }

        // Reserve the dialog title and footer even when the game layout is scaled down.
        var root = dialog.XamlRoot;
        void FitSettings()
        {
            // Keep the selector and dialog actions stationary when the page changes.
            tabs.Width = Math.Clamp(root.Size.Width - 96, 268, 900);
            bool shortDialog = root.Size.Height < 400;
            // The categories identify the settings dialog at the minimum height;
            // omit the redundant visible title to leave usable scroll space.
            if (tabs.Visibility == Visibility.Visible) dialog.Title = shortDialog ? null : title;
            double reserve = (shortDialog ? 100 : 156) + Math.Max(0, UiFonts.Size(FontRole.Button, 26) - 26) * 2;
            tabs.Height = Math.Clamp(root.Size.Height - reserve, 110, 940);
            bool compact = tabs.Width < 600 + Math.Max(0, UiFonts.Size(FontRole.Body, 200) - 200);
            foreach (var (row, caption, input) in settingsRows)
            {
                Grid.SetColumn(input, compact ? 0 : 1);
                Grid.SetRow(input, compact ? 1 : 0);
                Grid.SetColumnSpan(input, compact ? 2 : 1);
                Grid.SetColumnSpan(caption, compact ? 2 : 1);
                row.RowSpacing = compact ? 8 : 0;
            }
        }
        void OnRootChanged(XamlRoot sender, XamlRootChangedEventArgs args) => FitSettings();
        FitSettings();
        root.Changed += OnRootChanged;
        try { await dialog.ShowAsync(); }
        finally
        {
            root.Changed -= OnRootChanged;
            audio.SetVolumes(saved.PlaybackVolumes);
            audio.SoundFont = savedSoundFont;
            audio.MidiDestination = savedMidiDestination;
            audio.OriginalAudioFolder = saved.MaterialFolder;
            ApplyTheme(saved.ThemeColor, saved.DarkMode);
            screen.RequestedTheme = DisplayTheme;
        }
        return (saved, savedDebug);
    }

    private sealed record FontOption(string? Family, string Label)
    {
        public override string ToString() => Label;
    }

    private static ComboBox FontPicker(string label, string? saved, params FontOption[] choices)
    {
        var options = choices.ToList();
        var selected = options.Find(option => option.Family == saved);
        if (selected is null && !string.IsNullOrWhiteSpace(saved))
        {
            selected = new(saved, saved);
            options.Add(selected);
        }
        var picker = new ComboBox { ItemsSource = options, SelectedItem = selected ?? options[0] };
        StylePaperComboBox(picker, standardSize: true);
        AutomationProperties.SetName(picker, label);
        return picker;
    }

    private static SettingsCard Setting(string label, UIElement content)
    {
        var card = new SettingsCard
        {
            Header = Text(label, BodySize, role: FontRole.FieldLabel),
            Content = content, ContentAlignment = ContentAlignment.Vertical,
            HorizontalContentAlignment = HorizontalAlignment.Stretch,
            Padding = new Thickness(10, 8, 10, 8)
        };
        if (!UseContrastTheme)
        {
            card.Background = PopupPaper;
            card.BorderBrush = Edge;
        }
        return card;
    }

    private static SettingsExpander SettingsGroup(string label, params SettingsCard[] cards)
    {
        var group = new SettingsExpander
        {
            Header = Text(label, BodySize, role: FontRole.FieldLabel),
            HorizontalAlignment = HorizontalAlignment.Stretch
        };
        if (!UseContrastTheme)
        {
            // The toolkit renders the expander heading as a SettingsCard in its template.
            group.Resources["SettingsCardBackground"] = PopupPaper;
            group.Resources["SettingsCardBackgroundPointerOver"] = PaperHover;
            group.Resources["SettingsCardBackgroundPressed"] = PaperPressed;
            group.Resources["SettingsCardBorderBrush"] = Edge;
            group.Resources["SettingsCardBorderBrushPointerOver"] = Edge;
            group.Resources["SettingsCardBorderBrushPressed"] = SelectionOutline;
        }
        AutomationProperties.SetName(group, label);
        foreach (var card in cards) group.Items.Add(card);
        return group;
    }

    private static void StyleExpander(Expander expander)
    {
        if (UseContrastTheme) return;
        expander.Background = PopupPaper;
        expander.BorderBrush = Edge;
        expander.Resources["ExpanderHeaderBackground"] = CaptionPaper;
        expander.Resources["ExpanderHeaderBorderBrush"] = Edge;
        expander.Resources["ExpanderHeaderBorderPointerOverBrush"] = Edge;
        expander.Resources["ExpanderHeaderBorderPressedBrush"] = AccentText;
        expander.Resources["ToggleButtonBackgroundPointerOver"] = PaperHover;
        expander.Resources["ToggleButtonBackgroundPressed"] = PaperPressed;
    }

    private static StackPanel SettingsRow(params UIElement[] controls)
    {
        var row = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
        foreach (var control in controls) row.Children.Add(control);
        return row;
    }

    private static CheckBox Check(string label, bool value) => new PointerCheckBox()
    {
        Content = label, IsChecked = value,
        FontFamily = UiFonts.For(FontRole.Body), FontSize = UiFonts.Size(FontRole.Body, BodySize)
    };

    private static Slider VolumeSlider(string label, int value, CheckBox enabled, out Grid row)
    {
        var percentage = new TextBlock
        {
            Text = $"{value}%", VerticalAlignment = VerticalAlignment.Center,
            HorizontalAlignment = HorizontalAlignment.Right, IsHitTestVisible = false,
            FontFamily = UiFonts.For(FontRole.Body), FontSize = UiFonts.Size(FontRole.Body, BodySize)
        };
        var slider = new Slider { Minimum = 0, Maximum = 100, Value = value };
        AutomationProperties.SetName(slider, label);
        slider.ValueChanged += (_, args) => percentage.Text = $"{args.NewValue:0}%";
        row = new Grid
        {
            ColumnSpacing = 12,
            ColumnDefinitions = { new ColumnDefinition(), new ColumnDefinition { Width = GridLength.Auto } },
            RowDefinitions = { new RowDefinition { Height = GridLength.Auto }, new RowDefinition { Height = GridLength.Auto } },
            Children = { enabled, percentage, slider }
        };
        row.ColumnDefinitions[0].MaxWidth=FormSizing.TextWidth("音量を調整するための操作領域を確保する",percentage.FontFamily,percentage.FontSize);
        Grid.SetColumn(percentage, 1);
        Grid.SetRow(slider, 1);
        Grid.SetColumnSpan(slider, 2);
        return slider;
    }
}
