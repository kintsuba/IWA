using System.Text.Json;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Windows.Storage.Pickers;
using static IWA.LedgerTheme;

namespace IWA;

internal readonly record struct AudioVolumes(int Music, int Effects);

internal sealed record ClientSettings(int Music = 30, int Effects = 30, bool PlayMusic = true,
    bool PlayEffects = true, bool StartFullScreen = false, bool OpenLastInn = false, bool CaptureStatusBar = true,
    string? ScreenshotFolder = null, ThemeColor ThemeColor = ThemeColor.Burgundy)
{
    private static string DirectoryPath
    {
        get
        {
            string inns = Path.TrimEndingDirectorySeparator(Path.GetFullPath(EngineClient.InnDirectory));
            return Path.GetDirectoryName(inns) ?? inns;
        }
    }
    private static string SettingsPath => Path.Combine(DirectoryPath, "settings.json");
    internal static string DefaultScreenshotFolder => Path.Combine(DirectoryPath, "Screenshots");
    internal string ScreenshotDirectory => ScreenshotFolder ?? DefaultScreenshotFolder;

    internal AudioVolumes PlaybackVolumes => new(PlayMusic ? Music : 0, PlayEffects ? Effects : 0);

    internal static ClientSettings Load()
    {
        try
        {
            string path = File.Exists(SettingsPath) ? SettingsPath : Path.Combine(DirectoryPath, "audio-settings.json");
            if (File.Exists(path) && JsonSerializer.Deserialize<ClientSettings>(File.ReadAllText(path)) is { } saved)
                return saved with
                {
                    Music = Math.Clamp(saved.Music, 0, 100),
                    Effects = Math.Clamp(saved.Effects, 0, 100),
                    ScreenshotFolder = saved.ScreenshotFolder is { } folder && Path.IsPathFullyQualified(folder) ? folder : null,
                    ThemeColor = Enum.IsDefined(saved.ThemeColor) ? saved.ThemeColor : ThemeColor.Burgundy
                };
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or JsonException)
        {
            System.Diagnostics.Trace.TraceWarning("Could not load settings: {0}", error);
        }
        return new();
    }

    internal void Save()
    {
        string path = SettingsPath;
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        string temporary = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            File.WriteAllText(temporary, JsonSerializer.Serialize(this));
            File.Move(temporary, path, overwrite: true);
        }
        finally { File.Delete(temporary); }
    }
}

internal static class SettingsDialog
{
    internal static async Task<ClientSettings> ShowAsync(XamlRoot root, ClientSettings original, GameAudio audio)
    {
        var playMusic = Check("BGMを再生する", original.PlayMusic);
        var music = VolumeSlider("BGM", original.Music, playMusic, out var musicRow);
        var playEffects = Check("効果音を再生する", original.PlayEffects);
        var effects = VolumeSlider("効果音", original.Effects, playEffects, out var effectsRow);
        var fullScreen = Check("起動時に全画面表示にする", original.StartFullScreen);
        var themeColor = new ComboBox
        {
            Header = Text("テーマカラー", 16, role: FontRole.FieldLabel),
            ItemsSource = new[] { "えんじ", "紺", "深緑" },
            SelectedIndex = (int)original.ThemeColor,
            MinWidth = 150
        };
        StylePaperComboBox(themeColor);
        AutomationProperties.SetName(themeColor, "テーマカラー");
        themeColor.SelectionChanged += (_, _) => ApplyColor((ThemeColor)themeColor.SelectedIndex);
        var lastInn = Check("起動時に最後に開いた宿に入る", original.OpenLastInn);
        var statusBar = Check("スクリーンショットにステータスバーを含める", original.CaptureStatusBar);
        string? screenshotFolder = original.ScreenshotFolder;
        const string folderLabel = "スクリーンショットの保存先";
        var folderPath = new TextBox { IsReadOnly = true, Text = original.ScreenshotDirectory };
        AutomationProperties.SetName(folderPath, folderLabel);
        ToolTipService.SetToolTip(folderPath, folderPath.Text);
        var chooseFolder = Button("変更…");
        chooseFolder.FontSize = UiFonts.Size(FontRole.Button, 14);
        AutomationProperties.SetName(chooseFolder, "保存先のフォルダーを選択");
        var resetFolder = Button("既定に戻す");
        resetFolder.FontSize = chooseFolder.FontSize;
        resetFolder.IsEnabled = screenshotFolder is not null;
        var folderSettings = new Grid
        {
            ColumnSpacing = 8, RowSpacing = 4,
            ColumnDefinitions =
            {
                new ColumnDefinition(),
                new ColumnDefinition { Width = GridLength.Auto },
                new ColumnDefinition { Width = GridLength.Auto }
            },
            RowDefinitions = { new RowDefinition { Height = GridLength.Auto }, new RowDefinition { Height = GridLength.Auto } },
            Children =
            {
                Text(folderLabel, 16, role: FontRole.FieldLabel),
                chooseFolder, resetFolder, folderPath
            }
        };
        Grid.SetColumn(chooseFolder, 1);
        Grid.SetColumn(resetFolder, 2);
        Grid.SetRow(folderPath, 1);
        Grid.SetColumnSpan(folderPath, 3);
        var status = new TextBlock { TextWrapping = TextWrapping.Wrap, Visibility = Visibility.Collapsed };
        var tabs = new Pivot
        {
            Items =
            {
                Tab("一般", lastInn, statusBar, folderSettings),
                Tab("画面", fullScreen, themeColor),
                Tab("サウンド", musicRow, effectsRow)
            }
        };
        var dialog = new ContentDialog
        {
            XamlRoot = root, Title = "設定", PrimaryButtonText = "保存", CloseButtonText = "キャンセル",
            DefaultButton = ContentDialogButton.Primary,
            RequestedTheme = ElementTheme.Light,
            Background = Brush(0xF8ECD6), Foreground = Ink, BorderBrush = Binding, CornerRadius = new CornerRadius(3),
            FontFamily = UiFonts.For(FontRole.Body),
            Content = new Grid
            {
                RowDefinitions = { new RowDefinition(), new RowDefinition { Height = GridLength.Auto } },
                Children = { tabs, status }
            }
        };
        dialog.Resources["ContentDialogTopOverlay"] = dialog.Background;
        dialog.Resources["AccentFillColorDefaultBrush"] = Seal;
        dialog.Resources["AccentFillColorSecondaryBrush"] = Seal;
        dialog.Resources["AccentFillColorTertiaryBrush"] = Seal;
        dialog.Resources["AccentButtonBackground"] = Seal;
        dialog.Resources["AccentButtonBackgroundPointerOver"] = Seal;
        dialog.Resources["AccentButtonBackgroundPressed"] = Binding;
        dialog.Resources["AccentButtonForeground"] = Ivory;
        dialog.Resources["AccentButtonForegroundPointerOver"] = Ivory;
        dialog.Resources["AccentButtonForegroundPressed"] = Ivory;
        tabs.Resources["PivotHeaderItemForegroundSelected"] = Seal;
        tabs.Resources["PivotHeaderItemForegroundSelectedPointerOver"] = Seal;
        tabs.Resources["PivotHeaderItemForegroundSelectedPressed"] = Seal;
        Grid.SetRow(status, 1);

        ClientSettings Read() => new((int)music.Value, (int)effects.Value,
            playMusic.IsChecked == true, playEffects.IsChecked == true,
            fullScreen.IsChecked == true, lastInn.IsChecked == true, statusBar.IsChecked == true, screenshotFolder,
            (ThemeColor)themeColor.SelectedIndex);

        void SetScreenshotFolder(string? folder)
        {
            screenshotFolder = folder;
            folderPath.Text = folder ?? ClientSettings.DefaultScreenshotFolder;
            ToolTipService.SetToolTip(folderPath, folderPath.Text);
            resetFolder.IsEnabled = folder is not null;
            status.Visibility = Visibility.Collapsed;
        }
        resetFolder.Click += (_, _) => SetScreenshotFolder(null);
        chooseFolder.Click += async (_, _) =>
        {
            chooseFolder.IsEnabled = false;
            dialog.IsPrimaryButtonEnabled = false;
            status.Visibility = Visibility.Collapsed;
            try
            {
                var picker = new FolderPicker { SuggestedStartLocation = PickerLocationId.PicturesLibrary };
                picker.FileTypeFilter.Add("*");
                WinRT.Interop.InitializeWithWindow.Initialize(picker,
                    Microsoft.UI.Win32Interop.GetWindowFromWindowId(root.ContentIslandEnvironment.AppWindowId));
                if (await picker.PickSingleFolderAsync() is { Path.Length: > 0 } folder)
                    SetScreenshotFolder(folder.Path);
            }
            catch (Exception error)
            {
                System.Diagnostics.Trace.TraceWarning("Could not choose the screenshot folder: {0}", error);
                status.Text = "フォルダーを選択できませんでした。";
                status.Visibility = Visibility.Visible;
            }
            finally
            {
                chooseFolder.IsEnabled = true;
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
        dialog.PrimaryButtonClick += (_, args) =>
        {
            try
            {
                var updated = Read();
                updated.Save();
                saved = updated;
            }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException)
            {
                args.Cancel = true;
                status.Text = "設定を保存できませんでした。";
                status.Visibility = Visibility.Visible;
            }
        };
        try { await dialog.ShowAsync(); }
        finally
        {
            audio.SetVolumes(saved.PlaybackVolumes);
            ApplyColor(saved.ThemeColor);
        }
        return saved;
    }

    private static PivotItem Tab(string title, params UIElement[] controls)
    {
        var panel = new StackPanel { Spacing = 4, Padding = new Thickness(0, 4, 4, 4) };
        foreach (var control in controls) panel.Children.Add(control);
        return new PivotItem
        {
            Header = title, Margin = new Thickness(0),
            Content = new ScrollViewer { Content = panel, VerticalScrollBarVisibility = ScrollBarVisibility.Auto }
        };
    }

    private static CheckBox Check(string label, bool value) => new() { Content = label, IsChecked = value };

    private static Slider VolumeSlider(string label, int value, CheckBox enabled, out Grid row)
    {
        var percentage = new TextBlock
        {
            Text = $"{value}%", VerticalAlignment = VerticalAlignment.Center,
            HorizontalAlignment = HorizontalAlignment.Right, IsHitTestVisible = false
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
        Grid.SetColumn(percentage, 1);
        Grid.SetRow(slider, 1);
        Grid.SetColumnSpan(slider, 2);
        return slider;
    }
}
