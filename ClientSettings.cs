using System.Text.Json;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;

namespace IWA;

internal readonly record struct AudioVolumes(int Music, int Effects);

internal sealed record ClientSettings(int Music = 30, int Effects = 30, bool PlayMusic = true,
    bool PlayEffects = true, bool StartFullScreen = false, bool OpenLastInn = false, bool CaptureStatusBar = true)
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

    internal AudioVolumes PlaybackVolumes => new(PlayMusic ? Music : 0, PlayEffects ? Effects : 0);

    internal static ClientSettings Load()
    {
        try
        {
            string path = File.Exists(SettingsPath) ? SettingsPath : Path.Combine(DirectoryPath, "audio-settings.json");
            if (File.Exists(path) && JsonSerializer.Deserialize<ClientSettings>(File.ReadAllText(path)) is { } saved)
                return saved with { Music = Math.Clamp(saved.Music, 0, 100), Effects = Math.Clamp(saved.Effects, 0, 100) };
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
        var lastInn = Check("起動時に最後に開いた宿に入る", original.OpenLastInn);
        var statusBar = Check("スクリーンショットにステータスバーを含める", original.CaptureStatusBar);
        var status = new TextBlock { TextWrapping = TextWrapping.Wrap, Visibility = Visibility.Collapsed };
        var tabs = new Pivot
        {
            Items =
            {
                Tab("一般", lastInn, statusBar),
                Tab("画面", fullScreen),
                Tab("サウンド", musicRow, effectsRow)
            }
        };
        var dialog = new ContentDialog
        {
            XamlRoot = root, Title = "設定", PrimaryButtonText = "保存", CloseButtonText = "キャンセル",
            DefaultButton = ContentDialogButton.Primary,
            Content = new Grid
            {
                RowDefinitions = { new RowDefinition(), new RowDefinition { Height = GridLength.Auto } },
                Children = { tabs, status }
            }
        };
        Grid.SetRow(status, 1);

        ClientSettings Read() => new((int)music.Value, (int)effects.Value,
            playMusic.IsChecked == true, playEffects.IsChecked == true,
            fullScreen.IsChecked == true, lastInn.IsChecked == true, statusBar.IsChecked == true);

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
        finally { audio.SetVolumes(saved.PlaybackVolumes); }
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
