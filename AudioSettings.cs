using System.Text.Json;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;

namespace IWA;

internal sealed record AudioVolumes(int Music = 30, int Effects = 30)
{
    private static string SettingsPath => Path.Combine(
        Path.GetDirectoryName(Path.GetFullPath(Path.TrimEndingDirectorySeparator(EngineClient.InnDirectory)))!,
        "audio-settings.json");

    internal static AudioVolumes Load()
    {
        try
        {
            if (File.Exists(SettingsPath) && JsonSerializer.Deserialize<AudioVolumes>(File.ReadAllText(SettingsPath)) is { } saved)
                return new(Math.Clamp(saved.Music, 0, 100), Math.Clamp(saved.Effects, 0, 100));
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or JsonException)
        {
            System.Diagnostics.Trace.TraceWarning("Could not load audio settings: {0}", error);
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

internal static class AudioSettings
{
    internal static async Task ShowAsync(XamlRoot root, GameAudio audio)
    {
        var original = audio.Volumes;
        var music = VolumeSlider("BGM", original.Music);
        var effects = VolumeSlider("効果音", original.Effects);
        var status = new TextBlock { TextWrapping = TextWrapping.Wrap, Visibility = Visibility.Collapsed };
        var dialog = new ContentDialog
        {
            XamlRoot = root, Title = "音量設定", PrimaryButtonText = "保存", CloseButtonText = "キャンセル",
            DefaultButton = ContentDialogButton.Primary,
            Content = new StackPanel { Spacing = 12, Children = { music, effects, status } }
        };
        music.ValueChanged += (_, _) => audio.SetVolumes(new((int)music.Value, (int)effects.Value));
        effects.ValueChanged += (_, _) => audio.SetVolumes(new((int)music.Value, (int)effects.Value));
        dialog.PrimaryButtonClick += (_, args) =>
        {
            try { audio.Volumes.Save(); }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException)
            {
                args.Cancel = true;
                status.Text = "音量設定を保存できませんでした。";
                status.Visibility = Visibility.Visible;
            }
        };
        dialog.Closing += (_, args) =>
        {
            if (args.Result != ContentDialogResult.Primary) audio.SetVolumes(original);
        };
        await dialog.ShowAsync();
    }

    private static Slider VolumeSlider(string label, int value)
    {
        var header = new TextBlock { Text = $"{label}　{value}%" };
        var slider = new Slider { Header = header, Minimum = 0, Maximum = 100, Value = value };
        AutomationProperties.SetName(slider, label);
        slider.ValueChanged += (_, args) => header.Text = $"{label}　{args.NewValue:0}%";
        return slider;
    }
}
